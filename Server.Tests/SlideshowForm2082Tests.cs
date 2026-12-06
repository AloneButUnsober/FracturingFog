// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2082 — Slideshow form redesign: the shared playlist (region restriction,
// filters, seeded shuffle-bag order, region's-own themes, leg speeds), the
// form's type / step visibility, region and theme pick modes (an empty pick is
// never "everything"), legacy preset mapping, category chips, Up next = the
// real playlist, estimate, the Fractured Waves hand-off (no nested modals) and
// source guards that every engine reads the one playlist.
// The data root is redirected per test process (TestDataRootIsolation).

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;

using FracturingFog.Abstractions;
using FracturingFog.Audio;
using FracturingFog.Models;
using FracturingFog.Slideshow;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection("OutputProfileStore")]
public sealed class SlideshowForm2082Tests
{
    // ReactiveUI must be built before any ReactiveCommand use (see AudioForm2084Tests).
    private static readonly object s_rxLock = new();
    private static bool s_rxReady;

    public SlideshowForm2082Tests()
    {
        lock (s_rxLock)
        {
            if (s_rxReady) return;
            try { ReactiveUI.Builder.RxAppBuilder.CreateReactiveUIBuilder().BuildApp(); }
            catch (InvalidOperationException) { /* already initialised elsewhere */ }
            s_rxReady = true;
        }
    }

    private static readonly SlideshowRegionInfo[] Universe =
    {
        new("Alpha", nameof(FractalType.Mandelbrot), "Standard"),
        new("Beta", nameof(FractalType.Mandelbrot), "High"),
        new("Gamma", nameof(FractalType.Julia), "Standard"),
        new("Delta", nameof(FractalType.BurningShip), "Draft"),
        new("Epsilon", nameof(FractalType.Julia), "Ultra"),
    };

    private static string Repo(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { ParamFormXaml.RepoRoot() }.Concat(parts).ToArray())).Replace("\r\n", "\n");

    private static SlideshowConfigFile FileWith(SlideshowConfig cfg)
        => new() { ActiveName = cfg.Name, Configs = { cfg } };

    /// <summary>A form wired the way the host wires it (universe + lists).</summary>
    private static SlideshowSettingsViewModel Form(SlideshowConfig cfg, IReadOnlyCollection<string>? favourites = null,
        IReadOnlyList<string>? themes = null, SlideshowFormResume? resume = null)
    {
        var vm = new SlideshowSettingsViewModel(FileWith(cfg), cfg.AudioReactive, resume)
        {
            RegionUniverse = _ => Universe,
            FavouriteRegions = () => favourites ?? Array.Empty<string>(),
        };
        vm.PopulateAvailableLists(Universe.Select(r => r.Name).ToList(), themes ?? new[] { "Fire", "Ice", "Moss" });
        return vm;
    }

    private static SlideshowConfig Commit(SlideshowSettingsViewModel vm)
    {
        vm.OkCommand.Execute().Subscribe(_ => { });
        return vm.Result!;
    }

    // ── Shared playlist ───────────────────────────────────────────────────

    [Fact]
    public void Region_restriction_empty_pick_is_never_everything()
    {
        Assert.Null(SlideshowPlaylist.RegionRestriction(new SlideshowConfig()));
        // Pre-#2082 presets kept a hand-pick in the list with no mode: still restricts.
        Assert.Equal(new[] { "Alpha" }, SlideshowPlaylist.RegionRestriction(
            new SlideshowConfig { IncludedRegions = { "Alpha" } })!);
        var empty = SlideshowPlaylist.RegionRestriction(new SlideshowConfig { RegionPick = SlideshowRegionPick.HandPicked });
        Assert.NotNull(empty);
        Assert.Empty(empty!);
        Assert.Empty(SlideshowPlaylist.FilterRegions(Universe, new SlideshowConfig { RegionPick = SlideshowRegionPick.Favourites }));
    }

    [Fact]
    public void Filter_applies_pick_type_and_quality_in_order()
    {
        var cfg = new SlideshowConfig
        {
            FilterFractalTypes = { nameof(FractalType.Mandelbrot), nameof(FractalType.Julia) },
            FilterQualityPresets = { "Standard", "Ultra" },
        };
        Assert.Equal(new[] { "Alpha", "Gamma", "Epsilon" }, SlideshowPlaylist.FilterRegions(Universe, cfg));
        cfg.RegionPick = SlideshowRegionPick.HandPicked;
        cfg.IncludedRegions = new List<string> { "epsilon", "Beta" };   // case-insensitive; Beta fails quality
        Assert.Equal(new[] { "Epsilon" }, SlideshowPlaylist.FilterRegions(Universe, cfg));
        Assert.Equal(Universe.Length, SlideshowPlaylist.FilterRegions(Universe, null).Count);
    }

    [Fact]
    public void Order_is_the_seeded_shuffle_bag()
    {
        var pool = Universe.Select(r => r.Name).ToList();
        var a = SlideshowPlaylist.Order(pool, 1234, 15);
        var b = SlideshowPlaylist.Order(pool, 1234, 15);
        Assert.Equal(a, b);                                    // same seed, same order
        Assert.Equal(15, a.Count);
        Assert.Equal(pool.OrderBy(x => x), a.Take(5).OrderBy(x => x));    // each once per cycle
        Assert.Equal(pool.OrderBy(x => x), a.Skip(5).Take(5).OrderBy(x => x));
        for (int i = 1; i < a.Count; i++) Assert.NotEqual(a[i - 1], a[i]);   // no back-to-back repeat

        // Same draws the engines make: ShuffleBag on RegionRandom(seed).
        var rng = SlideshowPlaylist.RegionRandom(1234);
        var bag = new ShuffleBag<string>(n => rng.Next(n), StringComparer.Ordinal);
        Assert.Equal(a, Enumerable.Range(0, 15).Select(_ => bag.Draw(pool)).ToList());

        Assert.Empty(SlideshowPlaylist.Order(Array.Empty<string>(), 1, 5));
        Assert.Single(SlideshowPlaylist.Order(new[] { "Solo" }, 0, 1));
    }

    [Fact]
    public void Region_own_themes_intersect_the_pool_or_fall_back()
    {
        var pool = new[] { "Fire", "Ice", "Moss" };
        Assert.Equal(new[] { "Fire", "Moss" }, SlideshowPlaylist.ThemesForRegion(pool, new[] { "moss", "fire", "Gone" }));
        Assert.Equal(pool, SlideshowPlaylist.ThemesForRegion(pool, new[] { "Gone" }));
        Assert.Equal(pool, SlideshowPlaylist.ThemesForRegion(pool, null));
        Assert.Equal(pool, SlideshowPlaylist.ThemesForRegion(pool, Array.Empty<string>()));
        Assert.True(SlideshowPlaylist.UsesRegionThemes(new SlideshowConfig { ThemePick = SlideshowThemePick.RegionOwn }));
        Assert.False(SlideshowPlaylist.UsesRegionThemes(new SlideshowConfig()));
    }

    [Fact]
    public void Leg_speeds_are_15_8_4()
    {
        Assert.Equal(15.0, VideoLegSpeed.SecondsFor("Slow", 0));
        Assert.Equal(8.0, VideoLegSpeed.SecondsFor("Medium", 0));
        Assert.Equal(4.0, VideoLegSpeed.SecondsFor("fast", 0));
        Assert.Equal(8.0, VideoLegSpeed.SecondsFor("nonsense", 0));
        Assert.Equal(600.0, VideoLegSpeed.SecondsFor("Custom", 9999));
        Assert.Equal("Custom", VideoLegSpeed.PresetFor(30));
        Assert.Equal("Fast", VideoLegSpeed.PresetFor(4));
        var v = new VideoSettingsConfig();
        Assert.Equal(VideoLegSpeed.Medium, v.SecondsPerLeg);
    }

    // ── Form: type cards and steps ────────────────────────────────────────

    [Fact]
    public void Motion_step_only_for_video()
    {
        var vm = Form(new SlideshowConfig { Name = "S", Type = SlideshowType.Image });
        Assert.False(vm.Steps[(int)SlideshowStep.Motion].IsVisible);
        vm.SelectedStep = SlideshowStep.Motion;
        Assert.Equal(SlideshowStep.What, vm.SelectedStep);     // hidden step falls back

        vm.TypeCards[1].IsChecked = true;                      // Video card
        Assert.Equal(SlideshowType.Video, vm.Type);
        Assert.True(vm.Steps[(int)SlideshowStep.Motion].IsVisible);
        Assert.Equal(SlideshowStep.Motion, vm.SelectedStep);
        Assert.True(vm.IsStepMotion);
    }

    [Fact]
    public void Timer_and_music_pacing_are_exclusive()
    {
        var vm = Form(new SlideshowConfig { Name = "S" });
        Assert.True(vm.IsTimer);
        vm.IsMusic = true;
        Assert.True(vm.AudioReactive);
        Assert.False(vm.IsTimer);
        Assert.False(vm.TimingEnabled);
        Assert.True(Commit(vm).AudioReactive);
    }

    // ── Form: what plays ──────────────────────────────────────────────────

    [Fact]
    public void Empty_hand_pick_blocks_start_and_commits_the_pick()
    {
        var vm = Form(new SlideshowConfig { Name = "S" });
        Assert.Equal(Universe.Length, vm.PlayingCount);
        Assert.True(vm.CanStart);

        vm.RegionPick = SlideshowRegionPick.HandPicked;
        Assert.Equal(0, vm.PlayingCount);
        Assert.False(vm.CanStart);
        Assert.Contains("No regions picked", vm.StartBlockedText);
        Assert.Empty(vm.UpNext);

        vm.AvailableRegions.First(i => i.Name == "Gamma").IsChecked = true;
        Assert.Equal(1, vm.PlayingCount);
        Assert.True(vm.CanStart);
        var cfg = Commit(vm);
        Assert.Equal(SlideshowRegionPick.HandPicked, cfg.RegionPick);
        Assert.Equal(new[] { "Gamma" }, cfg.IncludedRegions);

        vm.RegionPick = SlideshowRegionPick.AllMatching;
        cfg = Commit(vm);
        Assert.Empty(cfg.IncludedRegions);                     // All matching keeps no list
        Assert.Null(SlideshowPlaylist.RegionRestriction(cfg));
    }

    [Fact]
    public void Favourites_are_snapshotted_into_the_preset()
    {
        var vm = Form(new SlideshowConfig { Name = "S" }, favourites: new[] { "Delta", "Beta", "NotARegion" });
        vm.RegionPick = SlideshowRegionPick.Favourites;
        Assert.Equal(2, vm.PlayingCount);
        var cfg = Commit(vm);
        Assert.Equal(SlideshowRegionPick.Favourites, cfg.RegionPick);
        Assert.Equal(new[] { "Delta", "Beta" }, cfg.IncludedRegions);   // --batch plays the same set

        var none = Form(new SlideshowConfig { Name = "S" });
        none.RegionPick = SlideshowRegionPick.Favourites;
        Assert.False(none.CanStart);
        Assert.Contains("No favourite regions", none.StartBlockedText);
    }

    [Fact]
    public void Filters_that_match_nothing_block_start()
    {
        var vm = Form(new SlideshowConfig { Name = "S" });
        vm.AvailableQualityPresets.First(i => i.Name == "Extreme").IsChecked = true;
        Assert.Equal(0, vm.PlayingCount);
        Assert.Contains("No regions match", vm.StartBlockedText);
    }

    [Fact]
    public void Theme_picks_commit_their_legacy_fields()
    {
        var vm = Form(new SlideshowConfig { Name = "S" });
        Assert.Equal(SlideshowThemePick.Any, vm.ThemePick);

        vm.ThemePick = SlideshowThemePick.Picked;
        Assert.False(vm.CanStart);                             // nothing ticked
        vm.AvailableThemes.First(i => i.Name == "Ice").IsChecked = true;
        Assert.True(vm.CanStart);
        var cfg = Commit(vm);
        Assert.Equal(new[] { "Ice" }, cfg.IncludedColorThemes);
        Assert.False(cfg.Timing.RandomizeThemes);

        vm.ThemePick = SlideshowThemePick.Random;
        cfg = Commit(vm);
        Assert.True(cfg.Timing.RandomizeThemes);
        Assert.Empty(cfg.IncludedColorThemes);                 // a hidden list never restricts

        vm.ThemePick = SlideshowThemePick.RegionOwn;
        cfg = Commit(vm);
        Assert.Equal(SlideshowThemePick.RegionOwn, cfg.ThemePick);
        Assert.False(cfg.Timing.RandomizeThemes);
        Assert.True(SlideshowPlaylist.UsesRegionThemes(cfg));
    }

    [Fact]
    public void Legacy_presets_map_to_pick_modes_and_custom_speed()
    {
        var legacy = new SlideshowConfig
        {
            Name = "Old",
            Type = SlideshowType.Video,
            IncludedRegions = { "Beta" },
            IncludedColorThemes = { "Moss" },
            Video = new VideoSettingsConfig { SpeedPreset = "Medium", SecondsPerLeg = 30 },
        };
        var vm = Form(legacy);
        Assert.Equal(SlideshowRegionPick.HandPicked, vm.RegionPick);
        Assert.True(vm.AvailableRegions.Single(i => i.Name == "Beta").IsChecked);
        Assert.Equal(1, vm.PlayingCount);
        Assert.Equal(SlideshowThemePick.Picked, vm.ThemePick);
        Assert.Equal("Custom", vm.VideoSpeedPreset);           // old Medium 30 s plays as before
        Assert.Equal(30, vm.VideoCustomSeconds);
        Assert.Equal(30, Commit(vm).Video!.SecondsPerLeg);

        var random = Form(new SlideshowConfig { Name = "R", Timing = { RandomizeThemes = true } });
        Assert.Equal(SlideshowThemePick.Random, random.ThemePick);
    }

    [Fact]
    public void Category_chip_ticks_its_types_and_shows_partial()
    {
        var vm = Form(new SlideshowConfig { Name = "S" });
        var chip = vm.TypeCategories.First(c => c.TypeNames.Contains(nameof(FractalType.Mandelbrot)));
        chip.IsChecked = true;
        foreach (var name in chip.TypeNames)
            Assert.True(vm.AvailableFractalTypes.Single(i => i.Name == name).IsChecked);
        Assert.Contains(nameof(FractalType.Mandelbrot), Commit(vm).FilterFractalTypes);

        if (chip.TypeNames.Count > 1)
        {
            vm.AvailableFractalTypes.Single(i => i.Name == chip.TypeNames[^1]).IsChecked = false;
            Assert.True(chip.IsPartial);
            Assert.False(chip.IsChecked);
        }
        // Categories with no region in the universe and nothing ticked are hidden.
        var present = Universe.Select(r => r.FractalType).ToHashSet();
        Assert.All(vm.TypeCategories, c => Assert.True(
            c.TypeNames.Any(present.Contains) || c.TypeNames.Any(n => vm.AvailableFractalTypes.Single(i => i.Name == n).IsChecked)));
    }

    // ── Up next + estimate ────────────────────────────────────────────────

    [Fact]
    public void Up_next_is_the_real_seeded_order()
    {
        var vm = Form(new SlideshowConfig { Name = "S", Timing = { RandomSeed = 77 } });
        var expected = SlideshowPlaylist.Order(Universe.Select(r => r.Name).ToList(), 77, SlideshowSettingsViewModel.UpNextCount);
        Assert.Equal(expected, vm.UpNext.Select(u => u.Name));
        Assert.Equal(Enumerable.Range(1, expected.Count), vm.UpNext.Select(u => u.Position));
        Assert.Contains("seed 77", vm.UpNextCaption);

        vm.ShuffleAgainCommand.Execute().Subscribe(_ => { });
        Assert.NotEqual(77, vm.RandomSeed);                    // a fixed seed is re-rolled, so Start plays what is shown
        Assert.Equal(SlideshowPlaylist.Order(Universe.Select(r => r.Name).ToList(), vm.RandomSeed, SlideshowSettingsViewModel.UpNextCount),
            vm.UpNext.Select(u => u.Name));

        var fresh = Form(new SlideshowConfig { Name = "F" });
        fresh.ShuffleAgainCommand.Execute().Subscribe(_ => { });
        Assert.Equal(0, fresh.RandomSeed);                     // seed 0 stays "fresh each run"
        Assert.Contains("sample order", fresh.UpNextCaption);
    }

    [Fact]
    public void Estimate_follows_pacing()
    {
        var vm = Form(new SlideshowConfig { Name = "S", Timing = { TotalDisplayMsPerRegion = 10_000 } });
        Assert.Equal("5 regions · ≈ 50 s per cycle", vm.EstimateText);
        vm.IsMusic = true;
        Assert.Equal("5 regions · length follows the music", vm.EstimateText);
        Assert.Equal("12 min", SlideshowSettingsViewModel.FormatDuration(720));
        Assert.Equal("1 h 05 min", SlideshowSettingsViewModel.FormatDuration(3900));
    }

    // ── Fractured Waves hand-off (no nested modals) ───────────────────────

    [Fact]
    public void Fractured_waves_hand_off_commits_pacing_and_resumes()
    {
        var vm = Form(new SlideshowConfig { Name = "S", AudioReactive = true });
        vm.AttachAudio(new AudioSettings { BeatsPerRegion = 16, BeatsPerTheme = 4, FadeBeatFraction = 1.0 });
        vm.SelectedStep = SlideshowStep.Pacing;
        vm.BeatsPerRegion = 32;
        vm.TotalDisplaySec = 42;
        bool pacing = false, closed = false;
        vm.AudioPacingCommitted += (_, _) => pacing = true;
        vm.FracturedWavesRequested += (_, _) => closed = true;

        vm.OpenFracturedWavesCommand.Execute().Subscribe(_ => { });
        Assert.True(pacing);
        Assert.True(closed);
        Assert.True(vm.FracturedWavesHandOff);
        var target = new AudioSettings();
        vm.ApplyAudioPacing(target);
        Assert.Equal(32, target.BeatsPerRegion);

        var resume = vm.Resume!;
        Assert.Equal(SlideshowStep.Pacing, resume.Step);
        Assert.True(resume.Dirty);
        var again = Form(new SlideshowConfig { Name = "S" }, resume: resume);
        Assert.Equal(SlideshowStep.Pacing, again.SelectedStep);
        Assert.True(again.Steps[(int)SlideshowStep.Pacing].IsChecked);   // rail matches the page
        Assert.False(again.Steps[(int)SlideshowStep.What].IsChecked);
        Assert.True(again.IsDirty);
        Assert.True(again.IsMusic);
        Assert.Equal(42, again.TotalDisplaySec);
    }

    [Fact]
    public void Music_pacing_unchanged_raises_no_commit()
    {
        var vm = Form(new SlideshowConfig { Name = "S", AudioReactive = true });
        vm.AttachAudio(new AudioSettings { BeatsPerRegion = 16 });
        bool pacing = false;
        vm.AudioPacingCommitted += (_, _) => pacing = true;
        vm.OpenFracturedWavesCommand.Execute().Subscribe(_ => { });
        Assert.False(pacing);
    }

    // ── Source guards: one playlist everywhere ────────────────────────────

    [Fact]
    public void Every_engine_reads_the_shared_playlist()
    {
        string engine = Repo("UI.Avalonia", "Slideshow", "SlideshowEngine.cs");
        Assert.Contains("SlideshowPlaylist.FilterRegions(", engine);
        Assert.Contains("SlideshowPlaylist.RegionRandom(", engine);
        Assert.Contains("SlideshowPlaylist.ThemesForRegion(", engine);

        string video = Repo("Engine", "Rendering", "FractalRenderHost.Video.cs");
        Assert.Contains("SlideshowPlaylist.FilterRegions(", video);
        Assert.Contains("SlideshowPlaylist.RegionRandom(", video);
        Assert.Contains("SlideshowPlaylist.ThemesForRegion(", video);

        string batch = Repo("Batch", "BatchRenderer.cs");
        Assert.Contains("SlideshowPlaylist.FilterRegions(", batch);
        Assert.Contains("SlideshowPlaylist.RegionRandom(", batch);
        Assert.Contains("SlideshowPlaylist.ThemesForRegion(", batch);

        string shell = Repo("UI.Avalonia", "ViewModels", "ShellViewModel.cs");
        Assert.Contains("RandomSeed = config.Timing.RandomSeed", shell);
    }

    [Fact]
    public void Form_opens_no_nested_dialogs()
    {
        string view = Repo("UI.Avalonia", "Views", "SlideshowSettingsView.axaml");
        Assert.DoesNotContain("ShowAudioDialogCommand", view);
        Assert.Contains("OpenFracturedWavesCommand", view);
        Assert.Contains("ItemsSource=\"{Binding UpNext}\"", view);
        string boot = Repo("Hosting", "AvaloniaShellBootstrap.cs");
        Assert.Contains("await OpenFracturedWavesAsync();", boot);
        Assert.Contains("resume: resume", boot);
    }
}
