// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2074: physics Params templates — tab flags that follow the view, the three-body
// diagram geometry, the Talbot profile plot, the formula editors' error spans and
// the black-hole layout chooser. (Page / tab invariants run in ParamsTemplates2073Tests.)

using System;
using System.Linq;

using FracturingFog;
using FracturingFog.Models;
using FracturingFog.Scattering;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class ParamsPhysics2074Tests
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
                FractalParamsViewModel.LagrangePointsProvider = ThreeBodySystem.LagrangePoints;
                FractalParamsViewModel.ThreeBodyOmegaProvider = ThreeBodySystem.Omega;
                FractalParamsViewModel.TalbotProfileProvider = TalbotCarpetCalculator.ProfileSamples;
                s_rxReady = true;
            }
        }
        return new FractalParamsViewModel(t, p ?? new FractalParameters());
    }

    [Fact]
    public void Three_body_launch_tab_follows_the_view()
    {
        var vm = Vm(FractalType.ThreeBodyBasins);
        vm.ThreeBodyView = ThreeBodyView.Fates;
        Assert.True(vm.BasLaunchTab);
        var raised = new System.Collections.Generic.List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.ThreeBodyView = ThreeBodyView.LagrangeBasins;
        Assert.False(vm.BasLaunchTab);   // launch rows are Fates-only
        Assert.Contains(nameof(FractalParamsViewModel.BasLaunchTab), raised);
        Assert.True(vm.BasSystemTab && vm.BasViewTab && vm.BasIntegrationTab);
    }

    [Fact]
    public void Waves_detections_tab_follows_the_show_view()
    {
        // Every Detections-page row is gated on the Detections view, so the tab must be too
        // (it showed empty for every other view before).
        var talbot = Vm(FractalType.TalbotCarpet);
        talbot.TalbotView = TalbotView.Intensity;
        Assert.False(talbot.WvDetectionsTab);
        var raised = new System.Collections.Generic.List<string?>();
        talbot.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        talbot.TalbotView = TalbotView.Detections;
        Assert.True(talbot.WvDetectionsTab);
        Assert.Contains(nameof(FractalParamsViewModel.WvDetectionsTab), raised);

        var slit = Vm(FractalType.SlitCascade);
        slit.SlitCascadeView = SlitCascadeView.Intensity;
        Assert.False(slit.WvDetectionsTab);
        slit.SlitCascadeView = SlitCascadeView.Detections;
        Assert.True(slit.WvDetectionsTab);
        Assert.True(slit.WvSourceTab && slit.WvViewTab);
    }

    [Fact]
    public void Mixmaster_has_no_system_tab_and_gravity_tabs_follow_the_type()
    {
        var mix = Vm(FractalType.MixmasterBasins);
        Assert.False(mix.BasSystemTab);
        Assert.True(mix.BasLaunchTab);

        var micro = Vm(FractalType.MicrolensingMap);
        Assert.False(micro.GoCameraTab);
        Assert.True(micro.GoIntegrationTab);
        var web = Vm(FractalType.CosmicWeb);
        Assert.True(web.GoCameraTab);
        Assert.False(web.GoIntegrationTab);
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(0.012)]
    [InlineData(0.1)]
    public void Three_body_geometry_matches_the_equilateral_point_analytically(double mu)
    {
        var vm = Vm(FractalType.ThreeBodyBasins, new FractalParameters { ThreeBodyMassRatio = mu });
        var g = vm.ThreeBodyGeometry!;
        Assert.NotNull(g);
        // L4 / L5 sit at unit distance from both primaries: Omega = (1 - mu + mu^2)/2 + 1,
        // so C(L4) = 2 Omega = 3 - mu (1 - mu) (FF's Omega, no added constant).
        Assert.Equal(3 - mu * (1 - mu), g.JacobiAt[3], 9);
        Assert.Equal(g.JacobiAt[3], g.JacobiAt[4], 12);
        // The necks open in order L1, L2, L3, L4/L5 as C falls (equal masses: L2 = L3).
        Assert.True(g.JacobiAt[0] > g.JacobiAt[1]);
        Assert.True(g.JacobiAt[1] >= g.JacobiAt[2] - 1e-9);
        Assert.True(g.JacobiAt[2] > g.JacobiAt[3]);
        var (lo, hi) = g.JacobiRange;
        Assert.True(lo < g.JacobiAt[3] && hi > g.JacobiAt[0]);
        // The bar round-trips its own marks.
        double t = ThreeBodyDiagram.BarFraction(g, g.JacobiAt[1]);
        Assert.Equal(g.JacobiAt[1], ThreeBodyDiagram.JacobiAtFraction(g, t), 3);
    }

    [Fact]
    public void Three_body_geometry_follows_the_mass_ratio()
    {
        var p = new FractalParameters { ThreeBodyMassRatio = 0.5 };
        var vm = Vm(FractalType.ThreeBodyBasins, p);
        var a = vm.ThreeBodyGeometry!;
        vm.ThreeBodyMassRatio = 0.012;
        var b = vm.ThreeBodyGeometry!;
        Assert.NotSame(a, b);
        Assert.Equal(0.012, b.Mu);
        Assert.Equal(0.5 - 0.012, b.Lagrange[3].X, 12);
    }

    [Fact]
    public void Talbot_profile_is_the_ronchi_square_wave()
    {
        var p = new FractalParameters { TalbotProfile = TalbotProfile.Ronchi, TalbotDuty = 0.5, TalbotModes = 512 };
        var vm = Vm(FractalType.TalbotCarpet, p);
        var s = vm.TalbotProfileSamples!;
        Assert.Equal(240, s.Length);
        double max = s.Max();
        // xi = 0 (index ~ middle) is inside a slit, xi = +-0.5 is on the bar between slits.
        int mid = (s.Length - 1) / 2, quarter = (s.Length - 1) / 4;
        Assert.True(s[mid] > 0.9 * max);
        Assert.True(s[mid - quarter] < 0.15 * max || s[mid + quarter] < 0.15 * max);
        Assert.Null(Vm(FractalType.SlitCascade).TalbotProfileSamples);
    }

    [Theory]
    [InlineData("x*x + y*q", "V: Unknown name 'q' at line 1, col 9.", "V: ", 8, 1)]
    [InlineData("a\nfoo(2)", "H: Function 'foo' at line 2, col 1 takes 1 arg(s), got 2.", "H: ", 2, 3)]
    [InlineData("x + y", "V: The expression is empty.", "V: ", 0, 5)]
    public void Formula_error_span_follows_line_and_column(string src, string err, string prefix, int start, int len)
    {
        Assert.Equal((start, len), FormulaEditor.ErrorSpan(src, err, prefix));
    }

    [Fact]
    public void Formula_error_span_ignores_other_boxes_errors()
    {
        Assert.Null(FormulaEditor.ErrorSpan("x", "Exit if: bad at line 1, col 1", "V: "));
        Assert.Null(FormulaEditor.ErrorSpan("x", "", "V: "));
        Assert.Null(FormulaEditor.ErrorSpan("x", "Harmonic: a vacuum spacetime", "U: "));
    }

    [Fact]
    public void Physics_forms_use_the_new_controls()
    {
        string basins = ParamFormXaml.Text("PhysicsBasinsForm");
        Assert.Contains("Formula=\"{Binding UserPotentialSource, Mode=TwoWay}\"", basins);
        Assert.Contains("Formula=\"{Binding UserHamSource, Mode=TwoWay}\"", basins);
        Assert.Contains("<c:ThreeBodyDiagram", basins);
        string optics = ParamFormXaml.Text("GravityOpticsForm");
        Assert.Contains("Formula=\"{Binding BlackHoleLensSource, Mode=TwoWay}\"", optics);
        Assert.Contains("<c:BlackHoleLayoutGlyph", optics);
        Assert.Contains("Elevation=\"{Binding BlackHoleInclination, Mode=TwoWay}\"", optics);
        Assert.Contains("<c:ProfilePlot", ParamFormXaml.Text("PhysicsWavesForm"));
    }

    [Fact]
    public void Every_layout_has_a_glyph()
    {
        foreach (var l in Enum.GetValues<BlackHoleLayout>())
            Assert.True(l is BlackHoleLayout.UserLens || BlackHoleLayoutGlyph.Centres(l).Length > 0, l.ToString());
        Assert.Equal(2, BlackHoleLayoutGlyph.Centres(BlackHoleLayout.Binary).Length);
        Assert.Equal(4, BlackHoleLayoutGlyph.Centres(BlackHoleLayout.Square).Length);
    }
}
