// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1245 — F8 / Shift+F8: one clock for every live animation. The wall clock is a test value and each player's
// tick is called directly, so nothing depends on the speed of the computer.

using System;
using System.Linq;
using System.Numerics;
using System.Reflection;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Hosting;
using FracturingFog.Input;
using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(LiveRenderHostCollection.Name)]   // a live host, and the clock is process-wide
public sealed class S1245AnimationKeysTests : IDisposable
{
    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private sealed class Counter : IParameterAnimator
    {
        public double Time;
        public string Name => "counter";
        public bool IsEnabled => true;
        public void Tick(double dt) => Time += dt;
    }

    private sealed class FakeLookAhead : IAnimationLookAhead
    {
        public bool? Paused;
        public bool StartAnimationLookAhead(AnimationData data, AnimationSettings settings, out string? reason) { reason = null; return true; }
        public void StopAnimationLookAhead() { }
        public void SetAnimationLookAheadPaused(bool paused) => Paused = paused;
        public bool IsAnimationLookAheadActive => false;
    }

    private readonly Func<DateTime> _wall = AnimationClock.Wall;
    private DateTime _now = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly FractalViewState _vs = new() { FractalType = FractalType.Mandelbrot, Zoom = 1 };
    private readonly FractalRenderHost _host;
    private readonly ShellViewModel _shell;

    public S1245AnimationKeysTests()
    {
        AnimationClock.StopAll();
        AnimationClock.Resume();
        AnimationClock.Wall = () => _now;
        _host = new FractalRenderHost(new NullRenderer(), _vs, 64, 36, ColorPalette.BuiltIns[0]);
        _shell = new ShellViewModel(_host, new FractalInputController(_vs), new HostColorThemeService(_host), new HostHelpContentProvider());
        AnimationBusHost.Bus!.ClearDynamic();
        AnimationBusHost.Bus.Refresh();
    }

    public void Dispose()
    {
        AnimationClock.StopAll();
        AnimationClock.Resume();
        AnimationClock.Wall = _wall;
        AnimationBusHost.Bus!.ClearDynamic();
        AnimationBusHost.Bus.Refresh();
        AnimationBusHost.LookAhead = null;
        _host.Dispose();
    }

    private void Wait(double seconds) => _now = _now.AddSeconds(seconds);

    private static void Tick(object player, string method)
        => player.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(player, new object?[] { null, EventArgs.Empty });

    [Fact]
    public void The_Clock_Stands_Still_While_Paused_And_Goes_On_Without_A_Jump()
    {
        var start = AnimationClock.UtcNow;
        var watch = new AnimationStopwatch();
        watch.Restart();
        Wait(2);
        AnimationClock.Pause();
        Wait(100);
        AnimationClock.Pause();                       // twice changes nothing
        Assert.Equal(2, (AnimationClock.UtcNow - start).TotalSeconds, 6);
        AnimationClock.Resume();
        Wait(1);
        Assert.Equal(3, (AnimationClock.UtcNow - start).TotalSeconds, 6);
        Assert.Equal(3, watch.Elapsed.TotalSeconds, 6);
        watch.Stop();
        Wait(5);
        Assert.Equal(3, watch.Elapsed.TotalSeconds, 6);
    }

    [Fact]
    public void A_Region_Animation_Holds_And_Goes_On_From_There()
    {
        var bus = AnimationBusHost.Bus!;
        var c = new Counter();
        bus.RegisterDynamic(c);
        bus.Refresh();
        Assert.True(_shell.AnyAnimationRunning);
        void Step() { Wait(0.05); Tick(bus, "OnTick"); bus.NotifyRenderCompleted(); }
        Step(); Step();
        Assert.Equal(0.1, c.Time, 6);
        _shell.ToggleAnimationsPaused();
        Assert.Contains("[PAUSED]", _shell.WindowTitle);
        for (int i = 0; i < 20; i++) Step();
        Assert.Equal(0.1, c.Time, 6);
        _shell.ToggleAnimationsPaused();
        Assert.DoesNotContain("[PAUSED]", _shell.WindowTitle);
        Step();
        Assert.Equal(0.15, c.Time, 6);
    }

    // #256: a region can wait with its animation. The next region's starts again, a scene shot of it plays, and a
    // look at it in a picker leaves the clock as it was.
    [Fact]
    public void A_Region_Without_Auto_Start_Waits_For_F8()
    {
        string tag = Guid.NewGuid().ToString("N"), waits = "waits " + tag, plays = "plays " + tag, still = "still " + tag, fog = "fog " + tag;
        string motion = "motion " + tag;
        Assert.True(new HostColorThemeService(_host).SaveAnimation(new AnimationData
        {
            Name = motion, TargetFractalTypes = { FractalType.Julia }, Tracks = { new AnimationTrack { ParamName = "JuliaC", Min = 0.1, Max = 1.0 } },
        }));
        var lib = FractalRegionLibrary.Instance;
        FractalRegion R(string name, string? animation, bool? auto, FractalType type = FractalType.Mandelbrot)
            => new() { Name = name, Zoom = 1, Iterations = 64, FractalType = type, AnimationName = animation, AutoStartAnimation = auto };
        void Go(string name, bool playing = false)
            => typeof(ShellViewModel).GetMethod("JumpToRegion", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(_shell, [name, playing]);
        try
        {
            foreach (var r in new[] { R(waits, motion, false, FractalType.Julia), R(plays, motion, null, FractalType.Julia), R(still, null, null), R(fog, null, false, FractalType.AcidWarp) }) lib.UserRegions.Add(r);

            Go(waits);
            Assert.True(AnimationClock.IsPaused);
            Assert.True(AnimationBusHost.Bus!.HasDynamic);
            _shell.ToggleAnimationsPaused();
            Assert.False(AnimationClock.IsPaused);

            Go(waits);
            Go(plays);
            Assert.False(AnimationClock.IsPaused);
            Go(waits);
            Go(still);   // the pause was the region's
            Assert.False(AnimationClock.IsPaused);
            Go(waits, playing: true);
            Assert.False(AnimationClock.IsPaused);

            Go(fog);     // palette rotation waits too, though switching it on starts the clock
            Assert.True(_shell.Main.PaletteCycleEnabled);
            Assert.True(AnimationClock.IsPaused);

            // The user's own pause is not ended by a region without an animation.
            Go(plays);
            AnimationClock.Pause();
            Go(still);
            Assert.True(AnimationClock.IsPaused);
            AnimationClock.Resume();

            // Shown in a picker, and back.
            Go(plays);
            var undo = (IBrowseUndo)typeof(ShellViewModel).GetMethod("NewBrowseUndo", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(_shell, null)!;
            undo.Before(new PickerEntry("r", "r", null, "", "", [], waits));
            Go(waits);
            Assert.True(AnimationClock.IsPaused);
            undo.Restore();
            Assert.False(AnimationClock.IsPaused);
        }
        finally { lib.UserRegions.RemoveAll(r => r.Name.EndsWith(tag)); }
    }

    [Fact]
    public void Palette_Cycling_And_The_Adaptive_Sweep_Hold_Together()
    {
        double Phase() => (double)typeof(MainViewModel).GetField("_paletteCyclePhase", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(_shell.Main)!;
        var menu = _shell.FloatingMenu;
        menu.AdaptiveSweepStart = 0; menu.AdaptiveSweepEnd = 100; menu.AdaptiveSweepDurationSeconds = 10;
        menu.AdaptiveSweepMode = FracturingFog.UI.Avalonia.ViewModels.AdaptiveSweepMode.Forward;
        _shell.Main.PaletteCycleEnabled = true;
        typeof(FloatingMenuViewModel).GetMethod("StartAdaptiveSweep", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(menu, null);
        void Step(double s) { Wait(s); Tick(_shell.Main, "OnPaletteCycleTick"); Tick(menu, "OnAdaptiveSweepTick"); }
        for (int i = 0; i < 10; i++) Step(0.2);
        double phase = Phase();
        int adaptive = menu.Adaptive;
        Assert.True(phase > 0);
        Assert.InRange(adaptive, 19, 21);
        _shell.ToggleAnimationsPaused();
        for (int i = 0; i < 10; i++) Step(0.2);
        Assert.Equal((phase, adaptive), (Phase(), menu.Adaptive));

        // Starting something else lets everything go on.
        _shell.Main.PaletteCycleEnabled = false;
        _shell.Main.PaletteCycleEnabled = true;
        Assert.False(AnimationClock.IsPaused);
        Step(1);
        Assert.InRange(menu.Adaptive, 29, 31);

        _shell.StopAnimations();
        Assert.False(_shell.Main.PaletteCycleEnabled);
        Assert.False(menu.IsAdaptiveSweeping);
        Assert.False(_shell.AnyAnimationRunning);
    }

    [Fact]
    public void Stopping_The_Julia_Orbit_Puts_C_Back()
    {
        var p = _vs.FractalParameters;
        p.JuliaC = new Complex(-0.4, 0.6);
        var vm = new FractalParamsViewModel(FractalType.Julia, p);
        vm.ToggleJuliaAnimateCommand.Execute().Subscribe();
        Assert.True(vm.JuliaAnimating && _shell.AnyAnimationRunning);
        p.JuliaC = new Complex(0.1, 0.1);              // moved by the orbit
        _shell.StopAnimations();
        Assert.False(vm.JuliaAnimating);
        Assert.Equal(new Complex(-0.4, 0.6), p.JuliaC);
    }

    [Fact]
    public void Stop_Clears_A_Region_Animation_And_The_Pause()
    {
        AnimationBusHost.Bus!.RegisterDynamic(new Counter());
        AnimationBusHost.Bus.Refresh();
        _shell.ToggleAnimationsPaused();
        Assert.True(AnimationClock.IsPaused);
        _shell.StopAnimations();
        Assert.False(AnimationClock.IsPaused);
        Assert.False(AnimationBusHost.Bus.HasDynamic);
        Assert.False(_shell.AnyAnimationRunning);
    }

    [Fact]
    public void Nothing_Running_Is_Not_Paused()
    {
        // Else the next animation would start frozen.
        _shell.ToggleAnimationsPaused();
        Assert.False(AnimationClock.IsPaused);
        Assert.Contains("No animation", _shell.Main.StatusText);
    }

    [Fact]
    public void The_Cached_Player_Follows_The_Pause()
    {
        var player = new FakeLookAhead();
        AnimationBusHost.LookAhead = player;
        AnimationClock.Pause();
        Assert.True(player.Paused);
        AnimationClock.Resume();
        Assert.False(player.Paused);
    }

    [Fact]
    public void No_Player_Reads_The_Wall_Clock()
    {
        // A new live animation has to take its time from AnimationClock, or F8 misses it.
        var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !System.IO.File.Exists(System.IO.Path.Combine(d.FullName, "FracturingFogCLD.sln"))) d = d.Parent;
        string dir = System.IO.Path.Combine(d!.FullName, "UI.Avalonia", "ViewModels");
        foreach (var f in new[] { "Animation/ParameterAnimationBus.cs", "MainViewModel.cs", "FloatingMenuViewModel.cs", "FractalParamsViewModel.cs" })
            foreach (var line in System.IO.File.ReadAllLines(System.IO.Path.Combine(dir, f)).Where(l => l.Contains("DateTime.UtcNow")))
                Assert.DoesNotMatch("(Tick|Started)", line);
    }
}
