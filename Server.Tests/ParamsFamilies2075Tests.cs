// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2075: 3D raymarched, Orbit density, Generative and Billiards Params templates —
// tab flags that follow a value, the iteration bands and slice dial mappings, the
// preset gallery, the Indra's Pearls preset refactor and the billiard table diagram.
// (Page / tab invariants run in ParamsTemplates2073Tests.)

using System;
using System.Linq;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection("FractalParamsStatics")]
public sealed class ParamsFamilies2075Tests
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
        // No off-screen renderer in the tests: the gallery shows names without pictures.
        FractalParamsViewModel.PresetThumbnailProvider = null;
        FractalParamsViewModel.BilliardSceneProvider = (fp) => BilliardRayInspector.Scene(fp, null);
        return new FractalParamsViewModel(t, p ?? new FractalParameters(),
            ifsPresets: new[] { "Fern", "Tree" }, attractorPresets: new[] { "Clifford", "De Jong" },
            attractorDefaults: name => name == "De Jong" ? (1.4, -2.3, 2.4, -2.1) : (-1.4, 1.6, 1.0, 0.7));
    }

    [Fact]
    public void Iteration_bands_show_only_where_they_split_the_image()
    {
        Assert.False(Vm(FractalType.BuddhaBrot).BuddhaUsesBands);
        Assert.False(Vm(FractalType.AntiBuddhabrot).ObChannelsTab);
        Assert.True(Vm(FractalType.Nebulabrot).BuddhaUsesBands);
        Assert.True(Vm(FractalType.AntiNebulabrot).ObChannelsTab);

        var dp = new FractalParameters();
        var dual = Vm(FractalType.DualBuddhabrot, dp);
        Assert.False(dual.BuddhaUsesBands);
        Assert.True(dual.ObChannelsTab && dual.ObColourTab);   // deposit / outcome rows, channel colours
        var raised = new System.Collections.Generic.List<string?>();
        dual.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        dual.DualBuddhaNebula = DualBuddhaNebula.CB;
        Assert.True(dual.BuddhaUsesBands);
        Assert.Contains(nameof(FractalParamsViewModel.BuddhaUsesBands), raised);
        // Dual's bands are its channel colours, labelled so colour is not the only cue.
        Assert.Equal(new[] { dp.DualBuddhaColorZ, dp.DualBuddhaColorCB, dp.DualBuddhaColorCE },
                     dual.IterationBandColours);
        Assert.Equal(new[] { "R", "G", "B" }, Vm(FractalType.Nebulabrot).IterationBandLabels);
    }

    [Fact]
    public void Iteration_bar_spans_three_decades_below_high()
    {
        // Defaults 500 / 5,000 / 50,000: three equal bands.
        Assert.Equal(1.0 / 3, IterationBands.Fraction(500, 50_000), 12);
        Assert.Equal(2.0 / 3, IterationBands.Fraction(5_000, 50_000), 12);
        Assert.Equal(1, IterationBands.Fraction(50_000, 50_000), 12);
        Assert.Equal(0, IterationBands.Fraction(10, 50_000), 12);
        // A drag lands on two significant figures and round-trips the marks.
        Assert.Equal(500, IterationBands.CountAt(1.0 / 3, 50_000));
        Assert.Equal(5_000, IterationBands.CountAt(2.0 / 3, 50_000));
        Assert.Equal(1_200, IterationBands.CountAt(IterationBands.Fraction(1_234, 50_000), 50_000));
    }

    // #2311 — opening Nebulabrot's Params crashed: the first render was ~0 wide and Math.Clamp's upper
    // bound (width - label) went negative inside Render. Dragging Mid with Low >= High threw the same way.
    [Theory]
    [InlineData(0.0, false)] [InlineData(0.0, true)] [InlineData(5.0, false)] [InlineData(5.0, true)]
    [InlineData(300.0, false)] [InlineData(300.0, true)]
    public void Tick_Labels_Stay_Inside_And_Never_Throw(double width, bool rightAlign)
    {
        const double label = 16.171875;   // the trace's label width
        foreach (double anchor in new[] { -10.0, 0, 3, width / 2, width, width + 10 })
        {
            double x = IterationBands.TickLeft(anchor, label, width, rightAlign);
            Assert.True(x >= 0, $"x {x} at anchor {anchor}");
            Assert.True(x <= Math.Max(0, width - label), $"x {x} past the bar at anchor {anchor}");
        }
        // Room to spare: centred (or right-aligned) on the anchor, as before.
        Assert.Equal(150 - label / 2, IterationBands.TickLeft(150, label, 300, false), 9);
        Assert.Equal(300 - label, IterationBands.TickLeft(300, label, 300, true), 9);
    }

    [Fact]
    public void Divider_Drags_Keep_Order_And_Never_Throw()
    {
        Assert.Equal(4_999, IterationBands.DragLow(8_000, 5_000));
        Assert.Equal(700, IterationBands.DragLow(700, 5_000));
        Assert.Equal(5_000, IterationBands.DragMid(5_000, 500, 50_000));
        Assert.Equal(501, IterationBands.DragMid(100, 500, 50_000));
        Assert.Equal(50_000, IterationBands.DragMid(90_000, 500, 50_000));
        // Low >= High (allowed by the view model): Mid pins at High instead of throwing.
        Assert.Equal(500, IterationBands.DragMid(2_000, 1_000, 500));
        Assert.Equal(500, IterationBands.DragMid(2_000, 500, 500));
    }

    [Fact]
    public void Slice_dial_maps_its_arc_to_the_value()
    {
        // Screen degrees, y down: the arc runs from the lower left (135) clockwise over
        // the top (270 = -90) to the lower right (45).
        Assert.Equal(0, SliceDial.FractionOfAngle(135), 12);
        Assert.Equal(0.5, SliceDial.FractionOfAngle(-90), 12);
        Assert.Equal(1, SliceDial.FractionOfAngle(45), 12);
        Assert.Equal(1, SliceDial.FractionOfAngle(60));    // in the gap, nearer the end
        Assert.Equal(0, SliceDial.FractionOfAngle(120));   // in the gap, nearer the start
        Assert.Equal(0, SliceDial.ValueAt(0.5, -2, 2), 12);
        Assert.Equal(-2, SliceDial.ValueAt(0, -2, 2), 12);
        Assert.Equal(1.5, SliceDial.ValueAt(SliceDial.FractionOfAngle(SliceDial.AngleOfFraction(0.875)), -2, 2), 12);
    }

    [Fact]
    public void Raymarch_tabs_follow_the_type()
    {
        var qj = Vm(FractalType.QuaternionJulia);
        Assert.True(qj.RmShapeTab && qj.RmSliceTab && qj.RmQualityTab && qj.RmMeshTab && qj.HasSliceDial);
        var bulb = Vm(FractalType.Mandelbulb);
        Assert.False(bulb.RmSliceTab);
        var mirror = Vm(FractalType.MirrorSpheres);
        Assert.False(mirror.RmMeshTab);   // no DE: no marching-cubes export
        Assert.True(mirror.RmQualityTab);
    }

    [Fact]
    public void Preset_gallery_lists_and_applies_the_presets()
    {
        var ifs = Vm(FractalType.IFS);
        Assert.True(ifs.GnPresetTab && ifs.GnGrowthTab);
        Assert.False(ifs.GnShapeTab);
        Assert.Equal(new[] { "Fern", "Tree" }, ifs.PresetTiles.Select(t => t.Name));
        ifs.SelectedPresetTile = ifs.PresetTiles[1];
        Assert.Equal("Tree", ifs.IfsPresetName);
        Assert.Same(ifs.PresetTiles[1], ifs.SelectedPresetTile);

        var att = Vm(FractalType.StrangeAttractor);
        att.SelectedPresetTile = att.PresetTiles.Single(t => t.Name == "De Jong");
        Assert.Equal(1.4, att.AttractorA, 12);   // the preset's defaults, as the combo did

        Assert.Empty(Vm(FractalType.Plasma).PresetTiles);
        Assert.False(Vm(FractalType.Dla).GnPresetTab);
    }

    [Fact]
    public void Thumbnail_parameters_carry_the_preset_with_a_smaller_budget()
    {
        var fp = new FractalParameters { IFSIterations = 5_000_000 };
        var ifs = Vm(FractalType.IFS, fp);
        var p = ifs.PresetParameters(FractalType.IFS, "Tree");
        Assert.Equal("Tree", p.IFSPresetName);
        Assert.True(p.IFSIterations <= 300_000);
        Assert.Equal(5_000_000, fp.IFSIterations);   // the live set is untouched

        var att = Vm(FractalType.StrangeAttractor);
        var q = att.PresetParameters(FractalType.StrangeAttractor, "De Jong");
        Assert.Equal((1.4, -2.3, 2.4, -2.1), (q.AttractorA, q.AttractorB, q.AttractorC, q.AttractorD));
    }

    [Theory]
    [InlineData("Maskit apple (μ = 2i)")]
    [InlineData("Grandma Cantor set")]
    [InlineData("Riley slice")]
    public void Indras_presets_write_the_same_values_live_and_for_thumbnails(string name)
    {
        var live = new FractalParameters();
        var vm = Vm(FractalType.IndrasPearls, live);
        vm.SelectedPresetTile = vm.PresetTiles.Single(t => t.Name == name);
        var q = vm.PresetParameters(FractalType.IndrasPearls, name);
        Assert.Equal(q.IndrasFamily, live.IndrasFamily);
        switch (q.IndrasFamily)
        {
            case IndrasGroupFamily.Maskit:
                Assert.Equal((q.IndrasMaskitMuRe, q.IndrasMaskitMuIm), (live.IndrasMaskitMuRe, live.IndrasMaskitMuIm));
                break;
            case IndrasGroupFamily.GrandmaRecipe:
                Assert.Equal((q.IndrasGrandmaTaRe, q.IndrasGrandmaTaIm, q.IndrasGrandmaTbRe, q.IndrasGrandmaTbIm),
                             (live.IndrasGrandmaTaRe, live.IndrasGrandmaTaIm, live.IndrasGrandmaTbRe, live.IndrasGrandmaTbIm));
                break;
            case IndrasGroupFamily.Riley:
                Assert.Equal((0.1, 0.93), (live.IndrasRileyCRe, live.IndrasRileyCIm));
                break;
        }
    }

    [Fact]
    public void Billiard_table_diagram_edits_the_layout()
    {
        var bp = new FractalParameters { BilliardGeometry = BilliardGeometry.ThreeDisk };
        var vm = Vm(FractalType.ChaoticBilliard, bp);
        var table = vm.BilliardTable!;
        Assert.NotNull(table.Scene);
        Assert.Equal(3, table.Scene!.Disks.Count);
        var d = table.Scene.Disks[0];
        Assert.True(table.BeginDrag(d.X, d.Y));
        table.DragTo(d.X * 1.05, d.Y * 1.05);
        table.EndDrag();
        Assert.Equal(BilliardGeometry.Custom, vm.BilliardGeometry);   // first edit makes the layout Custom
        Assert.True(vm.IsBilliardCustom);
        var disks = BilliardLayout.ParseCustomDisks(bp.BilliardCustomDisks);
        Assert.Equal(3, disks.Count);
        Assert.Contains(disks, x => Math.Abs(x.X - d.X * 1.05) < 1e-9 && Math.Abs(x.Y - d.Y * 1.05) < 1e-9);
        Assert.Null(Vm(FractalType.Mandelbulb).BilliardTable);
    }

    [Fact]
    public void Forms_use_the_new_controls()
    {
        string rm = ParamFormXaml.Text("Raymarch3DForm");
        Assert.Equal(4, rm.Split("<c:SliceDial").Length - 1);
        Assert.Contains("<pf:MeshExportPanel IsVisible=\"{Binding CanExportMesh}\"", rm);
        Assert.Contains("Text=\"centre x\"", rm);
        string ob = ParamFormXaml.Text("OrbitDensityForm");
        Assert.Contains("<c:IterationBands", ob);
        Assert.Equal(3, ob.Split("<ColorPicker").Length - 1);
        string gen = ParamFormXaml.Text("GenerativeForm");
        Assert.Equal(5, gen.Split("ItemsSource=\"{Binding PresetTiles}\"").Length - 1);
        Assert.Contains("SelectedItem=\"{Binding IndrasFamily, Mode=TwoWay}\"", gen);
        Assert.Contains("<c:SegChoice", gen);
        Assert.Contains("Inset=\"{Binding BilliardTable}\"", ParamFormXaml.Text("BilliardsForm"));
    }
}
