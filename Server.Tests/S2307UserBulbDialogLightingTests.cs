// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2307 — the User Bulb dialog's lighting knobs (light direction, Light 1-3 intensity, and the
// --param-only colours, Light 2/3 directions, shadow softness and sky) changed FractalParameters
// but not the image: since Phase 1c the renderer lights from FractalParameters.Lighting. The
// knobs now edit Lighting directly (they are aliases of its fields). These tests hold:
//   • each knob IS its Lighting field: same value both ways, and stock defaults unchanged;
//   • each knob reaches the pixels on the CPU and on the GPU route (ILGPU's CPU accelerator):
//     a knob change moves the frame off the stock frame (not vacuous), and gives the very bytes
//     of the same change made in Lighting (the independent route);
//   • old files: the legacy keys in saved params JSON never rendered, so loading them leaves the
//     lights alone, and they are no longer written; an old region's light direction is not
//     applied on recall either (its Lighting snapshot carries Light 1).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using FracturingFog;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering.Lighting;
using FracturingFog.UI.Avalonia.ViewModels;
using ILGPU;
using ILGPU.Runtime;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2307UserBulbDialogLightingTests
{
    private const int W = 48, H = 36;

    // (knob, a value off its default)
    public static readonly (string Key, object Value)[] Knobs =
    {
        ("UserBulbLightTheta", 2.5),
        ("UserBulbLightPhi", 1.0),
        ("UserBulbLight1Intensity", 2.2),
        ("UserBulbLight1Color", 0xFFFF8040u),
        ("UserBulbLight2Theta", 0.3),
        ("UserBulbLight2Phi", 0.9),
        ("UserBulbLight2Intensity", 1.5),
        ("UserBulbLight2Color", 0xFF40FF80u),
        ("UserBulbLight3Theta", 2.0),
        ("UserBulbLight3Phi", 1.2),
        ("UserBulbLight3Intensity", 1.5),
        ("UserBulbLight3Color", 0xFF8040FFu),
        ("UserBulbShadowSoft", 2.0),
        ("UserBulbBgTopColor", 0xFF60A0E0u),
        ("UserBulbBgBottomColor", 0xFFE0A060u),
    };

    /// <summary>The Lighting field a knob edits, read and written directly (the independent route).</summary>
    private static object Field(in LightingFxData fx, string key) => key switch
    {
        "UserBulbLightTheta" => (object)fx.Light1.Theta, "UserBulbLightPhi" => (object)fx.Light1.Phi,
        "UserBulbLight1Intensity" => (object)fx.Light1.Intensity, "UserBulbLight1Color" => (object)fx.Light1.Color,
        "UserBulbLight2Theta" => (object)fx.Light2.Theta, "UserBulbLight2Phi" => (object)fx.Light2.Phi,
        "UserBulbLight2Intensity" => (object)fx.Light2.Intensity, "UserBulbLight2Color" => (object)fx.Light2.Color,
        "UserBulbLight3Theta" => (object)fx.Light3.Theta, "UserBulbLight3Phi" => (object)fx.Light3.Phi,
        "UserBulbLight3Intensity" => (object)fx.Light3.Intensity, "UserBulbLight3Color" => (object)fx.Light3.Color,
        "UserBulbShadowSoft" => (object)fx.ShadowSoftK,
        "UserBulbBgTopColor" => (object)fx.BgTopColor, "UserBulbBgBottomColor" => (object)fx.BgBottomColor,
        _ => throw new ArgumentException(key),
    };

    private static void SetField(ref LightingFxData fx, string key, object v)
    {
        switch (key)
        {
            case "UserBulbLightTheta": fx.Light1.Theta = (double)v; break;
            case "UserBulbLightPhi": fx.Light1.Phi = (double)v; break;
            case "UserBulbLight1Intensity": fx.Light1.Intensity = (double)v; break;
            case "UserBulbLight1Color": fx.Light1.Color = (uint)v; break;
            case "UserBulbLight2Theta": fx.Light2.Theta = (double)v; break;
            case "UserBulbLight2Phi": fx.Light2.Phi = (double)v; break;
            case "UserBulbLight2Intensity": fx.Light2.Intensity = (double)v; break;
            case "UserBulbLight2Color": fx.Light2.Color = (uint)v; break;
            case "UserBulbLight3Theta": fx.Light3.Theta = (double)v; break;
            case "UserBulbLight3Phi": fx.Light3.Phi = (double)v; break;
            case "UserBulbLight3Intensity": fx.Light3.Intensity = (double)v; break;
            case "UserBulbLight3Color": fx.Light3.Color = (uint)v; break;
            case "UserBulbShadowSoft": fx.ShadowSoftK = (double)v; break;
            case "UserBulbBgTopColor": fx.BgTopColor = (uint)v; break;
            case "UserBulbBgBottomColor": fx.BgBottomColor = (uint)v; break;
            default: throw new ArgumentException(key);
        }
    }

    private static System.Reflection.PropertyInfo Prop(string key) =>
        typeof(FractalParameters).GetProperty(key) ?? throw new InvalidOperationException(key);

    [Fact]
    public void Each_Knob_Is_Its_Lighting_Field()
    {
        var stock = LightingFxData.CreateDefault();
        foreach (var (key, value) in Knobs)
        {
            var p = new FractalParameters();
            Assert.Equal(Field(stock, key), Prop(key).GetValue(p));   // defaults unchanged
            Prop(key).SetValue(p, value);
            Assert.Equal(value, Field(p.Lighting, key));               // knob → Lighting
            var fx = p.Lighting;
            SetField(ref fx, key, Field(stock, key));
            p.Lighting = fx;
            Assert.Equal(Field(stock, key), Prop(key).GetValue(p));   // Lighting → knob
            Assert.Equal(value, Prop(key).GetValue(new FractalParameters { Lighting = WithField(key, value) }));
        }
    }

    private static LightingFxData WithField(string key, object v)
    {
        var fx = LightingFxData.CreateDefault();
        SetField(ref fx, key, v);
        return fx;
    }

    /// <summary>A scene where every knob shows: Lights 2 and 3 on, shadows on (soft k shows), and
    /// the sky backdrop on with the bulb small enough that the sky fills the corners (with the
    /// backdrop off, rays that miss take the theme's in-set colour, as for any 3D family).</summary>
    private static LightingFxData Scene()
    {
        var fx = LightingFxData.CreateDefault();
        fx.Light2.Intensity = 0.6;
        fx.Light3.Intensity = 0.6;
        fx.ShadowSteps = 24;
        fx.ShadowLightMask = 0x7;
        fx.ShowSkyBackdrop = true;
        return fx;
    }

    private static (uint[] Color, GpuRoute Route) Render(FractalParameters fp, bool gpu)
    {
        fp.UserBulbSource = "z^8 + c";
        fp.UserBulbCompiler = UserBulbCompilerKind.Sandbox;
        fp.UserBulbBackend = gpu ? UserBulbBackendKind.GPU : UserBulbBackendKind.CPU;
        fp.UserBulbDEMode = UserBulbDEModeKind.Analytic;   // the DE the GPU route runs for z^8 + c
        fp.UserBulbIterations = 8;
        fp.UserBulbMaxSteps = 96;
        fp.UserBulbCameraDistance = 3.4;
        fp.UserBulbTemporalReuse = false;
        var calc = new UserBulbCalculator(W, H) { ColorMap = ColorPalette.BuiltIns[39], FractalParameters = fp };
        calc.Calculate(CancellationToken.None);
        return ((uint[])calc.ColorBuffer.Clone(), calc.LastGpuRoute);
    }

    private static T OnCpuAccelerator<T>(Func<T> body)
    {
        using var ctx = GpuAcceleratorHost.CreateContext();
        using var acc = ctx.Devices.First(d => d.AcceleratorType == AcceleratorType.CPU).CreateAccelerator(ctx);
        GpuAcceleratorHost.SetTestOverride(acc);
        try { return body(); }
        finally { GpuAcceleratorHost.SetTestOverride(null); }
    }

    private static void KnobsReachThePixels(bool gpu)
    {
        var stock = Render(new FractalParameters { Lighting = Scene() }, gpu);
        if (gpu) Assert.True(stock.Route.State == GpuRouteState.Gpu, $"stock frame did not run on the GPU ({stock.Route.Reason}: {stock.Route.Detail})");
        Assert.True(stock.Color.Distinct().Count() > 8, "precondition: the stock frame is not blank");
        foreach (var (key, value) in Knobs)
        {
            var viaKnob = new FractalParameters { Lighting = Scene() };
            Prop(key).SetValue(viaKnob, value);
            var knob = Render(viaKnob, gpu);
            var fx = Scene();
            SetField(ref fx, key, value);
            var direct = Render(new FractalParameters { Lighting = fx }, gpu);
            Assert.False(knob.Color.SequenceEqual(stock.Color), $"{key}: the knob did not change the {(gpu ? "GPU" : "CPU")} frame");
            Assert.True(knob.Color.SequenceEqual(direct.Color), $"{key}: the knob's frame is not the same change made in Lighting");
        }
    }

    [Fact]
    public void Each_Knob_Reaches_The_Cpu_Frame() => KnobsReachThePixels(gpu: false);

    [Fact]
    public void Each_Knob_Reaches_The_Gpu_Frame() => OnCpuAccelerator(() => { KnobsReachThePixels(gpu: true); return 0; });

    [Fact]
    public void Old_Saved_Dialog_Values_Do_Not_Move_The_Lights_And_Are_Not_Written()
    {
        // A pre-#2307 params file: the dialog's own fields, off their defaults, values that never rendered.
        string json = """{"UserBulbLightTheta":2.5,"UserBulbLight1Intensity":5.0,"UserBulbLight2Intensity":3.0,"UserBulbBgTopColor":4278190335,"UserBulbShadowSoft":0.5}""";
        var p = JsonSerializer.Deserialize<FractalParameters>(json)!;
        var stock = LightingFxData.CreateDefault();
        foreach (var (key, _) in Knobs)
            Assert.Equal(Field(stock, key), Field(p.Lighting, key));

        var lit = new FractalParameters { UserBulbLight1Intensity = 2.0 };
        string written = JsonSerializer.Serialize(lit);
        foreach (var (key, _) in Knobs)
            Assert.DoesNotContain("\"" + key + "\"", written);
    }

    [Fact]
    public void An_Old_Regions_Light_Direction_Is_Not_Applied_On_Recall()
    {
        var p = new FractalParameters { UserBulbLightTheta = 1.0, UserBulbLightPhi = 0.7 };
        var region = new FractalRegion
        {
            Name = "old bulb", FractalType = FractalType.UserBulb,
            UserBulbCameraDistance = 4.0, UserBulbCameraTheta = 0.4, UserBulbCameraPhi = 1.1,
            UserBulbLightTheta = 2.5, UserBulbLightPhi = 0.2,
        };
        region.ApplyHeadlessParams(p);
        Assert.Equal(4.0, p.UserBulbCameraDistance);   // precondition: the camera block was applied
        Assert.Equal(1.0, p.Lighting.Light1.Theta);
        Assert.Equal(0.7, p.Lighting.Light1.Phi);
    }
}

/// <summary>#2307 — the dialog shows the Lighting &amp; FX block's lights: edits made there (or by
/// the light-compass drag) reach its sliders when its window is activated.</summary>
[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S2307UserBulbDialogRefreshTests
{
    [Fact]
    public void The_Dialog_Picks_Up_Lighting_Edits_Made_Elsewhere()
    {
        LibraryTestHost.EnsureRx();
        var p = new FractalParameters();
        var vm = new UserBulbViewModel(p);
        Assert.Equal(1.0, vm.Light1);

        var fx = p.Lighting;
        fx.Light1.Intensity = 2.5;
        fx.Light2.Intensity = 0.75;
        fx.Light1.Theta = Math.PI / 2;
        p.Lighting = fx;   // the Params panel's Lighting & FX block
        Assert.Equal(1.0, vm.Light1);   // precondition: the dialog still shows the old value

        var raised = new List<string?>();
        vm.PropertyChanged += (_, e) => raised.Add(e.PropertyName);
        vm.RefreshLightingFromParams();
        Assert.Equal(2.5, vm.Light1);
        Assert.Equal(0.75, vm.Light2);
        Assert.Equal(90.0, vm.LightThetaDeg, 9);
        Assert.Contains(nameof(UserBulbViewModel.Light1), raised);

        vm.Light3 = 1.25;   // and a dialog edit lands in Lighting, leaving the others
        Assert.Equal(1.25, p.Lighting.Light3.Intensity);
        Assert.Equal(2.5, p.Lighting.Light1.Intensity);
    }
}
