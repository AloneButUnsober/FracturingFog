// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2198 — which animations play from the look-ahead cache: a user's region recall with
// look-ahead on; never an editor preview, scene or slideshow leg, and those stop it.
// A refused view falls back to the live bus.

using System.Collections.Generic;
using System.Linq;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.ViewModels.Animation;
using Xunit;

namespace FracturingFog.Server.Tests;

/// <summary>Classes that drive the static <see cref="AnimationBusHost"/> run one at a time.</summary>
[CollectionDefinition(Name)]
public sealed class AnimationBusHostCollection { public const string Name = "AnimationBusHost"; }

[Collection(AnimationBusHostCollection.Name)]
public sealed class S2198AnimationLookAheadRoutingTests
{
    private sealed class FakeLookAhead : IAnimationLookAhead
    {
        public bool Accept = true;
        public List<string> Calls { get; } = new();
        public bool IsAnimationLookAheadActive { get; private set; }

        public bool StartAnimationLookAhead(AnimationData data, AnimationSettings settings, out string? reason)
        {
            Calls.Add("start:" + data.Name);
            reason = Accept ? null : "refused for the test";
            IsAnimationLookAheadActive = Accept;
            return Accept;
        }

        public void StopAnimationLookAhead()
        {
            Calls.Add("stop");
            IsAnimationLookAheadActive = false;
        }
    }

    private static AnimationData Anim(string name = "a") => new()
    {
        Name = name,
        Tracks = { new AnimationTrack { ParamName = "BulbPower", Mode = AnimationMode.Sine, FrequencyHz = 0.5, Min = 4, Max = 9 } },
    };

    private static (FakeLookAhead Fake, FractalParameters P) Setup(bool enabled = true)
    {
        AnimationBusHost.Initialize(() => { });
        var fake = new FakeLookAhead();
        AnimationBusHost.LookAhead = fake;
        AnimationBusHost.Settings = new AnimationSettings { LookAheadEnabled = enabled };
        return (fake, new FractalParameters());
    }

    private static void TearDown()
    {
        AnimationBusHost.LoadRegionAnimation(null, new FractalParameters());
        AnimationBusHost.LookAhead = null;
        AnimationBusHost.InvalidateCeilingCache();
    }

    [Fact]
    public void A_Region_Recall_Plays_From_The_Cache_And_The_Bus_Stays_Idle()
    {
        var (fake, p) = Setup();
        try
        {
            AnimationBusHost.LoadRegionAnimation(Anim("r"), p, AnimationSessionMode.NewSession, allowLookAhead: true);
            Assert.Equal(new[] { "start:r" }, fake.Calls);
            Assert.True(AnimationBusHost.IsLookAheadPlaying);
            Assert.False(AnimationBusHost.Bus!.IsAnimating);
            Assert.Equal("r", AnimationBusHost.CurrentAnimationName);
        }
        finally { TearDown(); }
    }

    [Fact]
    public void Look_Ahead_Off_Or_A_Refusal_Plays_Live()
    {
        var (fake, p) = Setup(enabled: false);
        try
        {
            AnimationBusHost.LoadRegionAnimation(Anim(), p, AnimationSessionMode.NewSession, allowLookAhead: true);
            Assert.Empty(fake.Calls);
            Assert.True(AnimationBusHost.Bus!.IsAnimating);

            AnimationBusHost.Settings = new AnimationSettings { LookAheadEnabled = true };
            fake.Accept = false;
            AnimationBusHost.LoadRegionAnimation(Anim("b"), p, AnimationSessionMode.NewSession, allowLookAhead: true);
            Assert.Contains("start:b", fake.Calls);
            Assert.Equal("refused for the test", AnimationBusHost.LastLookAheadRefusal);
            Assert.True(AnimationBusHost.Bus.IsAnimating);
        }
        finally { TearDown(); }
    }

    [Fact]
    public void Previews_Scenes_And_Slideshow_Legs_Never_Use_The_Cache_And_Stop_It()
    {
        var (fake, p) = Setup();
        try
        {
            // The plain overload (slideshow legs) and an editor preview (Continue).
            AnimationBusHost.LoadRegionAnimation(Anim(), p);
            AnimationBusHost.LoadRegionAnimation(Anim(), p, AnimationSessionMode.Continue, allowLookAhead: true);
            Assert.DoesNotContain(fake.Calls, c => c.StartsWith("start", System.StringComparison.Ordinal));

            AnimationBusHost.LoadRegionAnimation(Anim("r"), p, AnimationSessionMode.NewSession, allowLookAhead: true);
            Assert.True(AnimationBusHost.IsLookAheadPlaying);
            AnimationBusHost.LoadRegionAnimation(Anim("edit"), p, AnimationSessionMode.Continue);
            Assert.False(AnimationBusHost.IsLookAheadPlaying);
            Assert.True(AnimationBusHost.Bus!.IsAnimating);

            AnimationBusHost.LoadRegionAnimation(Anim("r"), p, AnimationSessionMode.NewSession, allowLookAhead: true);
            AnimationBusHost.StopAndRestore(p);
            Assert.False(AnimationBusHost.IsLookAheadPlaying);

            AnimationBusHost.LoadRegionAnimation(Anim("r"), p, AnimationSessionMode.NewSession, allowLookAhead: true);
            Assert.True(AnimationBusHost.StopLookAhead());   // the slideshow's Start
            Assert.False(AnimationBusHost.IsLookAheadPlaying);

            AnimationBusHost.LoadRegionAnimation(Anim("r"), p, AnimationSessionMode.NewSession, allowLookAhead: true);
            AnimationBusHost.LoadRegionAnimation(null, p, AnimationSessionMode.NewSession, allowLookAhead: true);   // a region without one
            Assert.False(AnimationBusHost.IsLookAheadPlaying);
            Assert.Equal(fake.Calls.Count(c => c.StartsWith("start", System.StringComparison.Ordinal)), fake.Calls.Count(c => c == "stop"));
        }
        finally { TearDown(); }
    }
}
