// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2316 (bugs 2 and 3) — picking a saved User Bulb applied only the settings it carried and kept
// the previous bulb's value for every other one. Built-ins carry only what they need, so a bulb
// picked after the Kaleidoscopic IFS preset kept its KIFS scale (the scalar KIFS estimator then
// marched every bulb as colour-banded balls, until restart), after a Quat bulb kept Algebra =
// Quat, and kept the previous DE mode, iterations, cull radius and parameters. A field a saved
// bulb does not carry now goes back to its default, except the lights (Lighting & FX's, #2307)
// and the CPU / GPU backend. The headless --equation shares the load path (before: source only).
//
// Independent check: the expected values are FractalParameters' own defaults read from a fresh
// instance, and each test first sets every field away from its default so a reset is visible.

using System;
using System.Collections.Generic;
using FracturingFog;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S2316UserBulbLoadTests
{
    /// <summary>A parameters block left in the state a previous bulb leaves behind.</summary>
    private static FractalParameters Dirty()
    {
        var p = new FractalParameters
        {
            UserBulbAxisMode = UserBulbAxisModeKind.Quat,
            UserBulbDEMode = UserBulbDEModeKind.NonEscaping,
            UserBulbBackend = UserBulbBackendKind.GPU,
            UserBulbKifsScale = 3.0,
            UserBulbIterations = 12,
            UserBulbCullRadius = 9.0,
            UserBulbBailout = 64,
            UserBulbJuliaMode = true,
            UserBulbJuliaCX = 0.3,
            UserBulbCameraDistance = 11,
            UserBulbFogDensity = 0.4,
            UserBulbQuatSliceW = 0.7,
            UserBulbTime = 2.5,
            UserBulbDeBody = "dr*2",
        };
        p.UserBulbLight1Intensity = 2.25;
        p.UserBulbParams.Add(new UserBulbParam { Name = "k", Value = 3 });
        p.UserBulbChain.Add(new UserBulbChainStep { Source = "z^2 + c" });
        return p;
    }

    private static UserBulbEntry Builtin(string name, string source) => new()
    {
        Name = name, Source = source,
        Settings = new UserBulbSnapshot { Compiler = UserBulbCompilerKind.Sandbox },   // as SandboxPin()
    };

    private static void AssertReset(FractalParameters p)
    {
        var d = new FractalParameters();
        Assert.Equal(d.UserBulbAxisMode, p.UserBulbAxisMode);
        Assert.Equal(d.UserBulbDEMode, p.UserBulbDEMode);
        Assert.Equal(d.UserBulbKifsScale, p.UserBulbKifsScale);
        Assert.Equal(d.UserBulbIterations, p.UserBulbIterations);
        Assert.Equal(d.UserBulbCullRadius, p.UserBulbCullRadius);
        Assert.Equal(d.UserBulbBailout, p.UserBulbBailout);
        Assert.Equal(d.UserBulbJuliaMode, p.UserBulbJuliaMode);
        Assert.Equal(d.UserBulbJuliaCX, p.UserBulbJuliaCX);
        Assert.Equal(d.UserBulbCameraDistance, p.UserBulbCameraDistance);
        Assert.Equal(d.UserBulbFogDensity, p.UserBulbFogDensity);
        Assert.Equal(d.UserBulbQuatSliceW, p.UserBulbQuatSliceW);
        Assert.Equal(d.UserBulbTime, p.UserBulbTime);
        Assert.Null(p.UserBulbDeBody);
        Assert.Empty(p.UserBulbParams);
        Assert.Empty(p.UserBulbChain);
        // Not reset: the shared lights and the device choice.
        Assert.Equal(2.25, p.UserBulbLight1Intensity);
        Assert.Equal(UserBulbBackendKind.GPU, p.UserBulbBackend);
    }

    [Fact]
    public void A_Saved_Bulb_Resets_What_It_Does_Not_Carry()
    {
        var p = Dirty();
        Assert.NotEqual(new FractalParameters().UserBulbKifsScale, p.UserBulbKifsScale);   // precondition
        Builtin("zz2316-p8", "z^8 + c").ApplyTo(p);
        Assert.Equal("z^8 + c", p.UserBulbSource);
        Assert.Equal("zz2316-p8", p.UserBulbName);
        Assert.Equal(UserBulbCompilerKind.Sandbox, p.UserBulbCompiler);
        AssertReset(p);
    }

    [Fact]
    public void A_Saved_Bulb_Applies_What_It_Carries()
    {
        var p = Dirty();
        var e = Builtin("zz2316-kifs", "z");
        e.Settings!.KifsScale = 2.5; e.Settings.Iterations = 14; e.Settings.CullRadius = 8.5;
        e.Settings.Params = new List<UserBulbParam> { new() { Name = "s", Value = 1.5 } };
        e.Chain = new List<UserBulbChainStep> { new() { Source = "boxfold(z, 1.0)" }, new() { Source = "z*2.0 + c" } };
        e.ApplyTo(p);
        Assert.Equal(2.5, p.UserBulbKifsScale);
        Assert.Equal(14, p.UserBulbIterations);
        Assert.Equal(8.5, p.UserBulbCullRadius);
        Assert.Equal("s", Assert.Single(p.UserBulbParams).Name);
        Assert.Equal(2, p.UserBulbChain.Count);
        Assert.NotSame(e.Chain[0], p.UserBulbChain[0]);   // cloned, so editing never writes the entry
    }

    [Fact]
    public void A_Legacy_Entry_And_An_Import_Keep_What_They_Do_Not_Carry()
    {
        var p = Dirty();
        new UserBulbEntry { Name = "zz2316-legacy", Source = "z^8 + c" }.ApplyTo(p);   // no Settings
        Assert.Equal(3.0, p.UserBulbKifsScale);
        Assert.Equal(UserBulbAxisModeKind.Quat, p.UserBulbAxisMode);

        var q = Dirty();
        new UserBulbSnapshot { Iterations = 20 }.ApplyRenderFieldsTo(q, resetMissing: false);   // .fbulb import
        Assert.Equal(20, q.UserBulbIterations);
        Assert.Equal(3.0, q.UserBulbKifsScale);
        Assert.Single(q.UserBulbParams);
    }

    [Fact]
    public void Headless_Equation_Loads_The_Saved_Bulb_As_The_Editor_Does()
    {
        var e = Builtin("zz2316-batch-" + Guid.NewGuid().ToString("N"), "z^8 + c");
        e.Settings!.CullRadius = 8.5;
        e.Chain = new List<UserBulbChainStep> { new() { Source = "z^8 + c" } };
        var store = UserBulbStore.Instance;
        lock (store.Equations) store.Equations.Add(e);
        try
        {
            var p = Dirty();
            Assert.True(UserCodeSource.TryApplySaved(FractalType.UserBulb, e.Name, p, out var err), err);
            Assert.Equal(8.5, p.UserBulbCullRadius);
            Assert.Single(p.UserBulbChain);
            Assert.Equal(new FractalParameters().UserBulbKifsScale, p.UserBulbKifsScale);
        }
        finally { lock (store.Equations) store.Equations.Remove(e); }
    }

    [Fact]
    public void Editor_Switch_From_Kifs_Preset_Clears_Its_Settings()
    {
        LibraryTestHost.EnsureRx();
        string id = Guid.NewGuid().ToString("N");
        var kifs = Builtin("zz2316-kifs-" + id, "boxfold(z, 1.0)*3.0 + c");
        kifs.Settings!.KifsScale = 3.0; kifs.Settings.Iterations = 12; kifs.Settings.AxisMode = UserBulbAxisModeKind.Vec3;
        kifs.Settings.DEMode = UserBulbDEModeKind.Numerical;
        var bulb = Builtin("zz2316-p8-" + id, "z^8 + c");
        var p = new FractalParameters();
        var vm = new UserBulbViewModel(p);   // first: it (re)loads the store
        var store = UserBulbStore.Instance;
        lock (store.Equations) { store.Equations.Add(kifs); store.Equations.Add(bulb); }
        try
        {
            vm.LoadEquationByName(kifs.Name);
            Assert.Equal(3.0, vm.KifsScale);                                  // precondition
            Assert.Equal((int)UserBulbDEModeKind.Numerical, vm.DEModeIndex);

            vm.LoadEquationByName(bulb.Name);
            var d = new FractalParameters();
            Assert.Equal(d.UserBulbKifsScale, vm.KifsScale);                  // the controls ...
            Assert.Equal((int)d.UserBulbDEMode, vm.DEModeIndex);
            Assert.Equal(d.UserBulbIterations, vm.Iterations);
            Assert.Equal(d.UserBulbKifsScale, p.UserBulbKifsScale);           // ... and the render
            Assert.Equal(d.UserBulbDEMode, p.UserBulbDEMode);
            Assert.Equal("z^8 + c", p.UserBulbSource);
        }
        finally { lock (store.Equations) { store.Equations.Remove(kifs); store.Equations.Remove(bulb); } }
    }
}

/// <summary>#2316 — the Mandelbox built-in rendered as a ball with the box showing on it: at the
/// bulb defaults (8 iterations, bailout 16, cull r 2.5) most of the cull sphere never escapes,
/// so the march stopped on the sphere. Independent check: the box's own extent, measured here by
/// iterating the map (not read from the settings), must fit inside the built-in's cull radius and
/// the camera must sit outside it; and a render with the built-in's settings is not a filled disc.</summary>
[Collection(FractalRegionLibraryCollection.Name)]
public sealed class S2316MandelboxBuiltinTests
{
    private static double Fold(double a) => a > 1 ? 2 - a : a < -1 ? -2 - a : a;

    /// <summary>Farthest point along the body diagonal whose orbit stays bounded (scale 2).</summary>
    private static double DiagonalExtent()
    {
        double far = 0, u = 1 / Math.Sqrt(3);
        for (double r = 0; r < 15; r += 0.01)
        {
            double cx = r * u, x = 0, y = 0, z = 0; bool inside = true;
            for (int i = 0; i < 60 && inside; i++)
            {
                x = Fold(x); y = Fold(y); z = Fold(z);
                double r2 = x * x + y * y + z * z, k = r2 < 0.25 ? 4 : r2 < 1 ? 1 / r2 : 1;
                x = 2 * x * k + cx; y = 2 * y * k + cx; z = 2 * z * k + cx;
                inside = x * x + y * y + z * z < 1e8;
            }
            if (inside) far = r;
        }
        return far;
    }

    [Fact]
    public void Builtin_Settings_Cover_The_Box()
    {
        var s = FracturingFog.Models.UserBulbStore.MandelboxSettings();
        double extent = DiagonalExtent();
        Assert.InRange(extent, 6.0, 8.0);                 // precondition: the measure finds the box
        Assert.True(s.CullRadius > extent, $"cull {s.CullRadius} vs box {extent:F2}");
        Assert.True(s.CameraDistance > s.CullRadius, "camera outside the cull sphere");
        Assert.True(new FractalParameters().UserBulbCullRadius < extent, "precondition: the default cuts the box");
    }

    [Fact]
    public void Builtin_Settings_Render_The_Box_Not_A_Ball()
    {
        double Coverage(Action<FractalParameters> set)
        {
            var fp = new FractalParameters
            {
                UserBulbSource = "spherefold(boxfold(z, 1.0), 0.5, 1.0)*2.0 + c",
                UserBulbCompiler = UserBulbCompilerKind.Sandbox,
            };
            set(fp);
            var calc = new UserBulbCalculator(64, 64) { FractalParameters = fp };
            calc.Calculate();
            uint bg = calc.ColorBuffer[0];   // corner = sky
            int hit = 0;
            foreach (var c in calc.ColorBuffer) if (c != bg) hit++;
            return hit / (double)calc.ColorBuffer.Length;
        }
        // The default view fills the frame (the march stops on the cull sphere around the camera
        // target); the built-in's frames the box with sky around it.
        double before = Coverage(_ => { });
        var entry = new UserBulbEntry { Name = "zz2316-mbox", Source = "spherefold(boxfold(z, 1.0), 0.5, 1.0)*2.0 + c",
            Settings = FracturingFog.Models.UserBulbStore.MandelboxSettings() };
        double after = Coverage(p => entry.ApplyTo(p));
        Assert.True(before > 0.9, $"precondition: default render covers {before:P0}");
        Assert.InRange(after, 0.2, 0.8);
    }
}

