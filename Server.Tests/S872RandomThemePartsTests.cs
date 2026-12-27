// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #872 — each part of a random theme is optional: with a part off, nothing in it changes.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S872RandomThemePartsTests
{
    private static ColorThemeEditorViewModel Vm(ColorThemeKindDef kind)
    {
        var vm = new ColorThemeEditorViewModel(AnimationLifecycleTests.FakeService.Create(), null, null, viewParams: new FractalParameters()) { Kind = kind, UseRandomSeed = true };
        vm.UseRim = true;
        vm.Description = "mine";
        return vm;
    }

    private static readonly string[] Switches =
    {
        nameof(ColorThemeEditorViewModel.RandomIncludeStops), nameof(ColorThemeEditorViewModel.RandomIncludeCycle),
        nameof(ColorThemeEditorViewModel.RandomIncludeLights), nameof(ColorThemeEditorViewModel.RandomIncludeMaterial),
        nameof(ColorThemeEditorViewModel.RandomIncludeTrap), nameof(ColorThemeEditorViewModel.RandomIncludeInterpolation),
        nameof(ColorThemeEditorViewModel.RandomInclude3DLightColor), nameof(ColorThemeEditorViewModel.RandomIncludeInSet),
        nameof(ColorThemeEditorViewModel.RandomIncludePostFx), nameof(ColorThemeEditorViewModel.RandomIncludeSceneLightColor),
    };

    private static void Set(ColorThemeEditorViewModel vm, string name, bool on)
        => typeof(ColorThemeEditorViewModel).GetProperty(name)!.SetValue(vm, on);

    private static void Only(ColorThemeEditorViewModel vm, params string[] on)
    {
        foreach (var s in Switches) Set(vm, s, on.Contains(s));
    }

    private static void Roll(ColorThemeEditorViewModel vm, int seed)
    {
        vm.RandomSeedText = seed.ToString();
        vm.RandomizeCommand.Execute().Subscribe();
    }

    // The state of every part, by the switch that owns it.
    private static Dictionary<string, string> State(ColorThemeEditorViewModel vm)
    {
        static string Place(LightSourceRowVm l) => $"{l.Lx},{l.Ly},{l.Lz},{l.Shininess}";
        static string Colour(LightSourceRowVm l) => $"{l.DiffR},{l.DiffG},{l.DiffB},{l.SpecR},{l.SpecG},{l.SpecB}";
        var fx = ((FractalParameters)typeof(ColorThemeEditorViewModel).GetField("_viewParams", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(vm)!).Lighting;
        return new()
        {
            [Switches[0]] = string.Join(";", vm.Stops.Select(s => $"{s.Position},{s.R},{s.G},{s.B}")),
            [Switches[1]] = $"{vm.ColorOffset},{vm.ColorDensity},{vm.CycleSpeed},{vm.WrapMode},{vm.ScaleMode},{vm.SeamlessCycle},{vm.SparkleStride},{vm.SparkleBoost},{vm.XorLevels},{vm.XorMask}",
            [Switches[2]] = $"{vm.Steepness},{vm.Ambient},{vm.UseRim},{Place(vm.KeyLight)},{Place(vm.FillLight)},{Place(vm.RimLight)},{vm.KeySpec},{vm.FillSpec},{vm.FillDiff},{vm.RimSpec},{vm.RimDiff}",
            [Switches[3]] = $"{vm.PbrLightingMode},{vm.GlowExponent},{vm.GlowScale}," + string.Join(";", vm.MaterialBands.Select(b => $"{b.UpperT},{b.Metal},{b.Roughness}")),
            [Switches[4]] = $"{vm.TrapShape},{vm.TrapScale},{vm.TrapPower},{vm.ColorInterior}",
            [Switches[5]] = $"{vm.InterpSpace},{vm.InterpCurve},{vm.TransferFn},{vm.TransferStrength},{vm.PaletteGamma}",
            [Switches[6]] = $"{Colour(vm.KeyLight)},{Colour(vm.FillLight)},{Colour(vm.RimLight)}",
            [Switches[7]] = $"{vm.UseInSet},{vm.InSetR},{vm.InSetG},{vm.InSetB},{vm.InSetA}",
            [Switches[8]] = $"{vm.Brightness},{vm.Contrast},{vm.Adaptive}",
            [Switches[9]] = $"{fx.Light1.Color},{fx.Light2.Color},{fx.Light3.Color}",
        };
    }

    public static IEnumerable<object[]> Parts()
    {
        foreach (var kind in new[] { ColorThemeKindDef.Gradient, ColorThemeKindDef.Cycling, ColorThemeKindDef.Phong3D, ColorThemeKindDef.Pbr3D, ColorThemeKindDef.OrbitTrap })
            foreach (var s in Switches)
                yield return new object[] { kind, s };
    }

    private static bool Has(ColorThemeKindDef kind, string s) => s switch
    {
        nameof(ColorThemeEditorViewModel.RandomIncludeCycle) => kind != ColorThemeKindDef.Gradient,
        nameof(ColorThemeEditorViewModel.RandomIncludeLights) or nameof(ColorThemeEditorViewModel.RandomInclude3DLightColor) => kind is ColorThemeKindDef.Phong3D or ColorThemeKindDef.Pbr3D,
        nameof(ColorThemeEditorViewModel.RandomIncludeMaterial) => kind == ColorThemeKindDef.Pbr3D,
        nameof(ColorThemeEditorViewModel.RandomIncludeTrap) => kind == ColorThemeKindDef.OrbitTrap,
        _ => true,
    };

    [Theory]
    [MemberData(nameof(Parts))]
    public void One_Part_Alone_Changes_Only_Itself(ColorThemeKindDef kind, string part)
    {
        var vm = Vm(kind);
        Only(vm, part);
        Assert.Equal(Has(kind, part), vm.CanRandomize);
        var before = State(vm);
        var changed = new HashSet<string>();
        for (int seed = 1; seed <= 5; seed++)
        {
            Roll(vm, seed);
            foreach (var (k, v) in State(vm)) if (before[k] != v) changed.Add(k);
        }
        Assert.Equal(Has(kind, part) ? new[] { part } : Array.Empty<string>(), changed);
        if (part != Switches[0]) Assert.Equal("mine", vm.Description);
    }

    [Fact]
    public void Stops_Are_On_By_Default_And_The_Whole_Theme_Is_As_Before()
    {
        var vm = Vm(ColorThemeKindDef.Phong3D);
        Assert.True(vm.RandomIncludeStops);
        Roll(vm, 4711);
        var def = FracturingFog.Imaging.RandomThemeGenerator.Generate(ColorThemeKindDef.Phong3D, 4711);
        Assert.Equal(def.Stops.Select(s => (s.R, s.G, s.B)), vm.Stops.Select(s => (s.R, s.G, s.B)));
        Assert.Equal((decimal)def.Steepness, vm.Steepness);
        Assert.Contains("4711", vm.Description);
    }

    [Fact]
    public void Kept_Stops_Colour_The_Lights_And_The_In_Set()
    {
        var vm = Vm(ColorThemeKindDef.Phong3D);
        vm.RandomIncludeStops = false;
        vm.Stops.Clear();
        foreach (float p in new[] { 0f, 1f }) vm.Stops.Add(new ColorStopRowVm(new ColorStopDef { Position = p, R = 200, G = 0, B = 0 }, vm));
        Roll(vm, 99);
        // Artful: a stop blended 35 % to white, and 75 % to black.
        Assert.Equal(((byte)219, (byte)89, (byte)89), (vm.KeyLight.DiffR, vm.KeyLight.DiffG, vm.KeyLight.DiffB));
        Assert.Equal(((byte)50, (byte)0, (byte)0), (vm.InSetR, vm.InSetG, vm.InSetB));
    }
}
