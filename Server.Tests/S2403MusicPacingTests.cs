// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2403 — Follow the music: Fade x beat was saved and never used, a region ended after three
// themes whatever its beat count, and the form offered the music to Video slideshows, which
// ignore it. MusicPacing holds the rules; the loop below plays them the way the slideshow
// engine does (50 ms ticks, a timer that stands back while beats arrive).

using System;
using System.Collections.Generic;
using System.IO;
using FracturingFog.Audio;
using FracturingFog.Models;
using FracturingFog.Slideshow;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public class S2403MusicPacingTests
{
    private static MusicPacing Beats(MusicPacing m, int n, ref double now, double gap = 0.5)
    {
        for (int i = 0; i < n; i++) { now += gap; m.OnBeat(now); }
        return m;
    }

    [Fact]
    public void Themes_and_the_region_change_on_their_beats()
    {
        var m = new MusicPacing { BeatsPerTheme = 8, BeatsPerRegion = 32 };
        double now = 0;
        var log = new List<string>();
        for (int beat = 1; beat <= 64; beat++)
        {
            Beats(m, 1, ref now);
            if (m.TakeRegion()) log.Add($"R{beat}");
            if (m.TakeTheme()) log.Add($"T{beat}");
        }
        // The region wins on the shared beat, and both counts start again there.
        Assert.Equal(new[] { "T8", "T16", "T24", "R32", "T40", "T48", "T56", "R64" }, log);
    }

    [Fact]
    public void The_music_leads_only_while_beats_arrive()
    {
        var m = new MusicPacing();
        Assert.False(m.Leads(0));                       // silent from the start: the timer runs
        double now = 100;
        Beats(m, 1, ref now);
        Assert.True(m.Leads(now + 2.0));                // two beats at 60 BPM
        Assert.False(m.Leads(now + MusicPacing.SilenceSeconds));
        m.Reset();
        Assert.False(m.Leads(now));
    }

    [Fact]
    public void A_change_that_came_due_while_a_region_was_rendered_does_not_end_it_again()
    {
        var m = new MusicPacing { BeatsPerTheme = 4, BeatsPerRegion = 8 };
        double now = 0;
        Beats(m, 8, ref now);
        Assert.True(m.TakeRegion());
        Beats(m, 9, ref now);                           // a slow render: a whole region of beats
        m.RegionShown();
        Assert.False(m.TakeRegion());
        Assert.False(m.TakeTheme());
        Beats(m, 3, ref now);                           // the count ran on: beat 12 since the last region
        Assert.True(m.TakeTheme());
    }

    [Fact]
    public void A_region_that_ends_on_the_timer_starts_the_counts_again()
    {
        var m = new MusicPacing { BeatsPerTheme = 4, BeatsPerRegion = 8 };
        double now = 0;
        Beats(m, 7, ref now);
        m.RegionEndedOtherwise();
        Assert.False(m.TakeTheme());
        Beats(m, 7, ref now);
        Assert.False(m.TakeRegion());
        Beats(m, 1, ref now);
        Assert.True(m.TakeRegion());
    }

    [Theory]
    [InlineData(120, 0.75, 375)]
    [InlineData(60, 1.25, 1250)]
    [InlineData(200, 0.1, 120)]                         // never under 120 ms
    [InlineData(120, 8.0, 4000)]
    public void Fades_last_the_set_part_of_a_beat(double bpm, double beats, int ms)
    {
        var m = new MusicPacing { FadeBeats = beats };
        double now = 10;
        m.OnBeat(now);
        var (steps, step) = m.Fade(timerFadeMs: 2000, timerSteps: 22, bpm, now);
        Assert.InRange(steps * step, ms * 0.9, ms * 1.1);
        Assert.InRange(steps, 2, 22);
        Assert.True(step >= 28, $"{step} ms a step");   // shorter waits are rounded up by the timer
    }

    [Fact]
    public void Fades_keep_the_timer_length_without_a_tempo_or_beats()
    {
        var m = new MusicPacing();
        Assert.Equal((20, 100), m.Fade(2000, 20, bpm: 120, now: 0));     // no beat yet
        m.OnBeat(1);
        Assert.Equal((20, 100), m.Fade(2000, 20, bpm: 0, now: 1));       // tempo not known yet
        Assert.Equal((20, 100), m.Fade(2000, 20, bpm: 120, now: 60));    // the music stopped
        Assert.NotEqual((20, 100), m.Fade(2000, 20, bpm: 120, now: 1));
    }

    private static SlideshowSettingsViewModel Form(SlideshowType type, bool music)
    {
        var cfg = new SlideshowConfig { Name = "S", Type = type, AudioReactive = music };
        var file = new SlideshowConfigFile { ActiveName = "S" };
        file.Configs.Clear();
        file.Configs.Add(cfg);
        return new SlideshowSettingsViewModel(file, music);
    }

    [Fact]
    public void The_form_offers_the_music_to_image_and_animation_slideshows_only()
    {
        var vm = Form(SlideshowType.Image, music: true);
        var listen = new List<bool>();
        vm.ListeningChanged += (_, on) => listen.Add(on);
        Assert.True(vm.UsesMusic && vm.CanFollowMusic && !vm.UsesTimer);

        vm.Type = SlideshowType.Video;
        Assert.False(vm.UsesMusic);
        Assert.False(vm.CanFollowMusic);
        Assert.True(vm.UsesTimer);
        Assert.True(vm.AudioReactive);                  // the preset's choice is kept
        vm.Type = SlideshowType.Animation;
        Assert.True(vm.UsesMusic);
        vm.IsTimer = true;
        Assert.Equal(new[] { false, true, false }, listen);   // capture follows what is shown
    }

    private static string Repo(params string[] parts)
    {
        string dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "FracturingFogCLD.sln"))) dir = Path.GetDirectoryName(dir)!;
        return File.ReadAllText(Path.Combine(dir!, Path.Combine(parts)));
    }

    // The bug was a setting that nothing read: hold the wiring from the store to the fade.
    [Fact]
    public void Fade_x_beat_reaches_the_engine()
    {
        Assert.Contains("Math.Clamp(s.FadeBeatFraction", Repo("Hosting", "AvaloniaShellBootstrap.cs"));
        Assert.Contains("_slideshow.FadeBeats = cadence.FadeBeats;", Repo("UI.Avalonia", "ViewModels", "ShellViewModel.cs"));
        string engine = Repo("UI.Avalonia", "Slideshow", "SlideshowEngine.cs");
        Assert.Contains("_music.Fade(", engine);
        Assert.Contains("t >= themesPerRegion && !MusicLeads", engine);
    }
}
