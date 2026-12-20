// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1311 — the headless slideshow played Animation presets and the Adaptive sweep
// as held frames. SlideshowLegMotion is the pure part batch now shares with the
// interactive rules; these tests hold it to them:
//   • which legs animate (SlideshowEngine.ResolveLegAnimation's gate) and which
//     animation a region gets (AnimationLegPicker's rule, filters included);
//   • the sweep value per frame, checked against a re-run of the interactive tick
//     loop (SlideshowEngine.StartAdaptiveSweep: elapsed 0..cycle, reset to 0 when
//     looping, parked at the end otherwise) rather than against the helper's maths;
//   • the animation clock: the pose moves between frames of a leg.
// BatchRenderer itself is WinExe-only; the end-to-end check ran on the exe (four
// presets, frames kept): animated and swept legs change every frame.

using System;
using System.Collections.Generic;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Models;
using FracturingFog.Slideshow;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1311SlideshowLegMotionTests
{
    private static AnimationData Anim(string name, FractalType? target = null, string param = "DomainWarpStrength", params string[] tags)
    {
        var a = new AnimationData { Name = name };
        if (target is { } t) a.TargetFractalTypes.Add(t);
        a.Tags.AddRange(tags);
        a.Tracks.Add(new AnimationTrack { ParamName = param, Mode = AnimationMode.Sine, Min = 0, Max = 1, FrequencyHz = 0.5 });
        return a;
    }

    [Fact]
    public void Animation_Presets_Always_Animate_And_Image_Or_Video_Only_When_Enabled()
    {
        Assert.True(SlideshowLegMotion.AnimatesLegs(new SlideshowConfig { Type = SlideshowType.Animation }));
        Assert.False(SlideshowLegMotion.AnimatesLegs(new SlideshowConfig { Type = SlideshowType.Image }));
        Assert.True(SlideshowLegMotion.AnimatesLegs(new SlideshowConfig { Type = SlideshowType.Image, EnableAnimations = true }));
        Assert.False(SlideshowLegMotion.AnimatesLegs(new SlideshowConfig { Type = SlideshowType.Video }));
        Assert.True(SlideshowLegMotion.AnimatesLegs(new SlideshowConfig { Type = SlideshowType.Video, EnableAnimations = true }));
        Assert.False(SlideshowLegMotion.AnimatesLegs(null));
    }

    [Fact]
    public void The_Pick_Follows_The_Interactive_Rule()
    {
        var lib = new List<AnimationData>
        {
            Anim("Mandel only", FractalType.Mandelbrot),
            Anim("Julia drift", FractalType.Julia, tags: "calm"),
            Anim("Any type", tags: "wild"),
        };
        var cfg = new SlideshowConfig { Type = SlideshowType.Animation };

        // Not animating → static leg.
        Assert.Null(SlideshowLegMotion.PickLegAnimation(new SlideshowConfig(), lib, FractalType.Julia, "Julia drift", _ => 0));
        // The region's attached animation wins.
        Assert.Equal("Julia drift", SlideshowLegMotion.PickLegAnimation(cfg, lib, FractalType.Julia, "Julia drift", _ => 1)?.Name);
        // Random draw is over type-compatible animations only (Mandel only is out).
        var drawn = new HashSet<string>();
        for (int i = 0; i < 2; i++)
            drawn.Add(SlideshowLegMotion.PickLegAnimation(cfg, lib, FractalType.Julia, null, _ => i)!.Name);
        Assert.Equal(new HashSet<string> { "Julia drift", "Any type" }, drawn);
        // Randomise by type ignores the attachment; the tag filter narrows the pool.
        cfg.RandomizeAnimationsByFractalType = true;
        cfg.FilterAnimations = new List<string> { "wild" };
        Assert.Equal("Any type", SlideshowLegMotion.PickLegAnimation(cfg, lib, FractalType.Julia, "Julia drift", _ => 0)?.Name);
        // Nothing allowed → static leg.
        cfg.IncludedAnimations = new List<string> { "Mandel only" };
        Assert.Null(SlideshowLegMotion.PickLegAnimation(cfg, lib, FractalType.Julia, null, _ => 0));
    }

    // SlideshowEngine.StartAdaptiveSweep's loop, one tick per frame: emit the value at
    // elapsed; at the cycle end stop (the slider keeps the last value) or reset elapsed
    // to 0; then advance one tick.
    private static List<int> InteractiveSweep(AdaptiveSweepConfig s, int cycle, int frames)
    {
        var values = new List<int>();
        int start = Math.Clamp(s.Start, 0, 100), end = Math.Clamp(s.End, 0, 100);
        int elapsed = 0;
        bool stopped = false;
        int last = 0;
        for (int f = 0; f < frames; f++)
        {
            if (stopped) { values.Add(last); continue; }
            double phase = cycle > 0 ? Math.Clamp(elapsed / (double)cycle, 0.0, 1.0) : 1.0;
            last = AdaptiveSweepMath.Value(phase, start, end, s.Mode);
            values.Add(last);
            if (elapsed >= cycle)
            {
                if (!s.Loop) { stopped = true; continue; }
                elapsed = 0;
            }
            elapsed += 1;
        }
        return values;
    }

    [Theory]
    [InlineData(AdaptiveSweepMode.Forward, false)]
    [InlineData(AdaptiveSweepMode.Forward, true)]
    [InlineData(AdaptiveSweepMode.Reverse, true)]
    [InlineData(AdaptiveSweepMode.PingPong, false)]
    [InlineData(AdaptiveSweepMode.PingPong, true)]
    public void The_Sweep_Matches_The_Interactive_Tick_Loop(AdaptiveSweepMode mode, bool loop)
    {
        var cfg = new SlideshowConfig { AdaptiveSweep = new AdaptiveSweepConfig { Enabled = true, Start = 10, End = 90, Mode = mode, Loop = loop } };
        const int cycle = 24, frames = 80;
        var want = InteractiveSweep(cfg.AdaptiveSweep, cycle, frames);
        for (int f = 0; f < frames; f++)
            Assert.Equal(want[f], SlideshowLegMotion.AdaptiveAt(cfg, f, cycle, fixedValue: 37));
        Assert.Equal(AdaptiveSweepMath.Initial(10, 90, mode), SlideshowLegMotion.AdaptiveAt(cfg, 0, cycle, 37));
    }

    [Fact]
    public void No_Sweep_Keeps_The_Fixed_Adaptive()
    {
        Assert.Equal(37, SlideshowLegMotion.AdaptiveAt(new SlideshowConfig(), 12, 24, 37));
        Assert.Equal(37, SlideshowLegMotion.AdaptiveAt(null, 12, 24, 37));
    }

    [Fact]
    public void The_Animation_Pose_Moves_Within_A_Leg()
    {
        var a = Anim("Warp", FractalType.Julia);
        var p = new FractalParameters();
        a.ApplyAt(p, SlideshowLegMotion.AnimationSeconds(10, 30));
        double early = p.DomainWarpStrength;
        a.ApplyAt(p, SlideshowLegMotion.AnimationSeconds(25, 30));
        Assert.NotEqual(early, p.DomainWarpStrength);
        Assert.Equal(25 / 30.0, SlideshowLegMotion.AnimationSeconds(25, 30), 12);
    }

    [Fact]
    public void A_Driven_Constant_Is_Detected()
    {
        var a = Anim("C", FractalType.Julia, param: "JuliaC");
        Assert.True(SlideshowLegMotion.Drives(a, ConstantDriftResolver.ConstantParamName(FractalType.Julia)));
        Assert.False(SlideshowLegMotion.Drives(a, "PhoenixP"));
        Assert.False(SlideshowLegMotion.Drives(null, "JuliaC"));
    }
}
