// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2069: User Bulb (3D) redesign — param slider rows (scrub re-renders,
// rename recompiles), Auto-apply / Apply, chain summary and the light-angle
// compass maths.

using System;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class UserBulbRedesign2069Tests
{
    private static readonly object s_rxLock = new();
    private static bool s_rxReady;

    private static UserBulbViewModel Vm(out FractalParameters p)
    {
        lock (s_rxLock)
        {
            if (!s_rxReady)
            {
                try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
                catch (InvalidOperationException) { /* already initialised elsewhere */ }
                s_rxReady = true;
            }
        }
        p = new FractalParameters();
        p.UserBulbParams.Clear();
        p.UserBulbParams.Add(new UserBulbParam { Name = "power", Value = 8, Min = 2, Max = 12 });
        return new UserBulbViewModel(p);
    }

    [Fact]
    public void Param_rows_follow_the_params()
    {
        var vm = Vm(out _);
        Assert.Single(vm.ParamRows);
        Assert.Equal("power", vm.ParamRows[0].Name);
        Assert.Equal("2 … 12", vm.ParamRows[0].RangeText);
        vm.AddParamCommand.Execute().Subscribe();
        Assert.Equal(2, vm.ParamRows.Count);
    }

    [Fact]
    public void Scrubbing_a_param_re_renders_without_a_compile()
    {
        var vm = Vm(out var p);
        int renders = 0, compiles = 0;
        vm.RenderRequested += (_, _) => renders++;
        vm.CompileRequested += (_, _) => compiles++;
        vm.ParamRows[0].Value = 6.5;
        Assert.Equal(6.5, p.UserBulbParams[0].Value);
        Assert.Equal(1, renders);
        Assert.Equal(0, compiles);
        vm.ParamRows[0].Value = 6.5;              // no change, no render
        Assert.Equal(1, renders);
    }

    [Fact]
    public void Range_edits_only_move_the_slider_ends()
    {
        var vm = Vm(out var p);
        int renders = 0;
        vm.RenderRequested += (_, _) => renders++;
        vm.ParamRows[0].Max = 20;
        Assert.Equal(20, p.UserBulbParams[0].Max);
        Assert.Equal("2 … 20", vm.ParamRows[0].RangeText);
        Assert.Equal(0, renders);
    }

    [Fact]
    public void Apply_now_compiles_the_current_source()
    {
        var vm = Vm(out var p);
        int compiles = 0;
        vm.CompileRequested += (_, _) => compiles++;
        vm.Source = "return z*z + c;";
        vm.ApplyNow();
        Assert.Equal(1, compiles);
        Assert.Equal("return z*z + c;", p.UserBulbSource);
        Assert.False(vm.HasPendingApply);
    }

    [Fact]
    public void With_auto_apply_off_an_edit_waits_for_apply()
    {
        var vm = Vm(out var p);
        vm.AutoApply = false;
        int compiles = 0;
        vm.CompileRequested += (_, _) => compiles++;
        vm.Source = "return z + c;";
        Assert.True(vm.HasPendingApply);
        Assert.Equal(0, compiles);
        vm.AutoApply = true;                      // turning it back on applies the waiting edit
        Assert.Equal(1, compiles);
        Assert.Equal("return z + c;", p.UserBulbSource);
        Assert.False(vm.HasPendingApply);
    }

    [Fact]
    public void Chain_summary_counts_steps()
    {
        var vm = Vm(out _);
        Assert.Equal("empty", vm.ChainSummary);
        vm.AddChainCommand.Execute().Subscribe();
        Assert.Equal("1 step · overrides Step", vm.ChainSummary);
    }

    [Fact]
    public void Anim_slider_max_is_the_loop_or_ten_seconds()
    {
        var vm = Vm(out _);
        vm.AnimLoopSeconds = 0;
        Assert.Equal(10.0, vm.AnimSliderMax);
        vm.AnimLoopSeconds = 4.5;
        Assert.Equal(4.5, vm.AnimSliderMax);
    }

    [Theory]
    [InlineData(30, 45)]
    [InlineData(-120, 80)]
    [InlineData(170, 120)]
    [InlineData(0, 150)]
    public void Angle_compass_handle_and_drag_are_inverse(double theta, double phi)
    {
        var p = AngleCompass.HandleAt(theta, phi, 0, 0, 1);
        var (t, ph) = AngleCompass.AnglesAt(p.X, -p.Y, phi);
        Assert.Equal(theta, t, 0);
        Assert.Equal(phi, ph, 0);
    }

    [Fact]
    public void Angle_compass_keeps_the_hemisphere_and_clamps()
    {
        var (_, below) = AngleCompass.AnglesAt(0, 0, 150);
        Assert.Equal(179, below);                 // centre, below: straight down (clamped)
        var (_, above) = AngleCompass.AnglesAt(0, 0, 30);
        Assert.Equal(1, above);
        var (_, rim) = AngleCompass.AnglesAt(3, 0, 30);
        Assert.Equal(90, rim);
    }
}
