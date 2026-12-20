// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1405 — with no saved User Bulb source the editor showed its default
// (square-triplex) source, but the renderer compiled the parameters' blank source
// when the window opened (the host calls TriggerCompile, which compiles
// FractalParameters.UserBulbSource): "Source is empty" and a blank render until
// the first edit. The view model now seeds its default into the parameters, as
// SandboxViewModel does. Checked against the calculator itself: what the editor
// shows is what compiles.

using System;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1405UserBulbDefaultSourceTests
{
    private static readonly object s_rxLock = new();
    private static bool s_rxReady;

    private static void EnsureRx()
    {
        lock (s_rxLock)
        {
            if (s_rxReady) return;
            try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
            catch (InvalidOperationException) { /* already initialised elsewhere */ }
            s_rxReady = true;
        }
    }

    private static string Compile(FractalParameters p)
    {
        var calc = new UserBulbCalculator(16, 16) { FractalParameters = p };
        calc.Compile(p.UserBulbSource ?? string.Empty);
        Assert.True(calc.IsCompiled || calc.LastError.Length > 0, "precondition: the compile ran");
        return calc.LastError;
    }

    [Fact]
    public void A_Blank_Source_Opens_With_The_Shown_Default_Compiled()
    {
        EnsureRx();
        var p = new FractalParameters { UserBulbSource = null };
        Assert.Equal("Source is empty", Compile(p));   // precondition: blank does not compile

        var vm = new UserBulbViewModel(p);
        Assert.False(string.IsNullOrWhiteSpace(p.UserBulbSource));
        Assert.Equal(vm.Source, p.UserBulbSource);
        Assert.Equal(string.Empty, Compile(p));
    }

    [Fact]
    public void A_Saved_Source_Is_Left_As_It_Is()
    {
        EnsureRx();
        const string saved = "return new Vec3(z.X*z.X - z.Y*z.Y, 2*z.X*z.Y, z.Z) + c;";
        var p = new FractalParameters { UserBulbSource = saved };
        var vm = new UserBulbViewModel(p);
        Assert.Equal(saved, p.UserBulbSource);
        Assert.Equal(saved, vm.Source);
    }

    [Fact]
    public void A_Chain_With_No_Source_Is_Left_To_The_Chain()
    {
        EnsureRx();
        var p = new FractalParameters { UserBulbSource = "" };
        p.UserBulbChain.Add(new UserBulbChainStep { Source = "return z*z + c;" });
        _ = new UserBulbViewModel(p);
        Assert.Equal("", p.UserBulbSource);
    }
}
