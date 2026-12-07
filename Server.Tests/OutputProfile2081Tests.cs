// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2081 — one saved Output profile for Slideshow, Video Zoom, Scene export and
// Quick Record: the store (seeding, switching, editing, repair), the offline /
// batch encode mapping (and that the tokens parse back), the Command builder
// seed, the slideshow form's inline video motion, the editor, and that every
// tool shows the shared profile line while the Video Settings dialog is gone.
// The data root is redirected per test process (TestDataRootIsolation).

using System;
using System.IO;
using System.Linq;

using FracturingFog.Abstractions;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection("OutputProfileStore")]
public sealed class OutputProfile2081Tests : IDisposable
{
    private static string ProfilesFile => Path.Combine(AppDataPaths.Root, "output-profiles.json");
    private static string LegacyFile => Path.Combine(AppDataPaths.Root, "live-recording.json");

    public OutputProfile2081Tests()
    {
        Directory.CreateDirectory(AppDataPaths.Root);
        try { File.Delete(ProfilesFile); } catch { }
        try { File.Delete(LegacyFile); } catch { }
        OutputProfileStore.ResetForTests();
    }

    public void Dispose()
    {
        try { File.Delete(ProfilesFile); } catch { }
        try { File.Delete(LegacyFile); } catch { }
        OutputProfileStore.ResetForTests();
        LiveRecordingPrefsStore.ResetForTests();
    }

    private static string Repo(params string[] parts)
        => File.ReadAllText(Path.Combine(new[] { ParamFormXaml.RepoRoot() }.Concat(parts).ToArray())).Replace("\r\n", "\n");

    // ── Store ─────────────────────────────────────────────────────────────

    [Fact]
    public void First_run_seeds_Default_from_the_quick_record_prefs()
    {
        File.WriteAllText(LegacyFile,
            "{\"captureFps\": 24, \"format\": \"WebmVp9\", \"quality\": \"Low\", \"outputFps\": 25, " +
            "\"scalePercent\": 50, \"askOnStop\": false, \"outputFolder\": \"C:\\\\clips\"}");
        var p = OutputProfileStore.Current;
        Assert.Equal("Default", p.Name);
        Assert.Equal(LiveRecordingFormat.WebmVp9, p.Format);
        Assert.Equal(LiveRecordingQuality.Low, p.Quality);
        Assert.Equal(24, p.CaptureFps);
        Assert.Equal(25, p.OutputFps);
        Assert.Equal(50, p.ScalePercent);
        Assert.False(p.AskOnStop);
        Assert.Equal(@"C:\clips", p.OutputFolder);
        Assert.False(p.Record);                       // nothing records until asked
        Assert.Equal(55, p.TaaSmoothing);             // the old Video Settings defaults
        Assert.Equal(VideoIterCapMode.Global, p.IterCapMode);
    }

    [Fact]
    public void Profiles_switch_edit_and_persist_and_raise_changed()
    {
        int changed = 0;
        Action h = () => changed++;
        OutputProfileStore.Changed += h;
        try
        {
            OutputProfileStore.Put(new OutputProfile { Name = "Archive", Format = LiveRecordingFormat.MkvFfv1, Record = true });
            Assert.Equal("Archive", OutputProfileStore.Current.Name);   // Put selects by default
            OutputProfileStore.Select("default");                       // case-insensitive
            Assert.Equal("Default", OutputProfileStore.Current.Name);
            Assert.True(changed >= 2);

            OutputProfileStore.Current.TaaSmoothing = 80;
            OutputProfileStore.Save();
            Assert.True(OutputProfileStore.Rename("Archive", "Lossless"));
            Assert.False(OutputProfileStore.Rename("Lossless", "DEFAULT"));   // taken

            OutputProfileStore.ResetForTests();   // re-read from disk
            Assert.Equal(new[] { "Default", "Lossless" }, OutputProfileStore.Names);
            Assert.Equal(80, OutputProfileStore.Current.TaaSmoothing);
            var lossless = OutputProfileStore.Get("Lossless")!;
            Assert.True(lossless.Record);
            Assert.Equal(LiveRecordingFormat.MkvFfv1, lossless.Format);

            Assert.True(OutputProfileStore.Delete("Default"));
            Assert.Equal("Lossless", OutputProfileStore.Current.Name);      // the active one fell back
            Assert.False(OutputProfileStore.Delete("Lossless"));            // never delete the last
        }
        finally { OutputProfileStore.Changed -= h; }
    }

    [Fact]
    public void A_damaged_file_is_repaired_on_load()
    {
        File.WriteAllText(ProfilesFile,
            "{\"activeName\": \"Gone\", \"profiles\": [" +
            "{\"name\": \"A\", \"taaSmoothing\": 400, \"captureFps\": 0, \"scalePercent\": 2}," +
            "{\"name\": \"a\", \"taaSmoothing\": 10}, {\"name\": \"  \"}]}");
        Assert.Equal(new[] { "A", "Default" }, OutputProfileStore.Names);   // duplicate dropped, blank named
        var p = OutputProfileStore.Current;
        Assert.Equal("A", p.Name);                                         // unknown active → first
        Assert.Equal(100, p.TaaSmoothing);
        Assert.Equal(1, p.CaptureFps);
        Assert.Equal(10, p.ScalePercent);
    }

    // ── Encode mapping ────────────────────────────────────────────────────

    [Theory]
    [InlineData(LiveRecordingFormat.Mp4H264, LiveRecordingQuality.High, BatchLossless.HighQualityH264Mp4, true, null, null)]
    [InlineData(LiveRecordingFormat.Mp4H264, LiveRecordingQuality.Lossless, BatchLossless.LosslessH264Mp4, true, "h264", "h264")]
    [InlineData(LiveRecordingFormat.MkvFfv1, LiveRecordingQuality.High, BatchLossless.Ffv1Mkv, true, "ffv1", "ffv1")]
    [InlineData(LiveRecordingFormat.Gif, LiveRecordingQuality.High, BatchLossless.Gif, true, "gif", null)]
    [InlineData(LiveRecordingFormat.Mp4H265, LiveRecordingQuality.Medium, BatchLossless.HighQualityH264Mp4, false, null, null)]
    [InlineData(LiveRecordingFormat.WebmVp9, LiveRecordingQuality.Low, BatchLossless.HighQualityH264Mp4, false, null, null)]
    [InlineData(LiveRecordingFormat.PngSequence, LiveRecordingQuality.High, BatchLossless.HighQualityH264Mp4, false, null, null)]
    public void Formats_map_to_the_offline_encoders_and_batch_tokens(
        LiveRecordingFormat f, LiveRecordingQuality q, BatchLossless offline, bool exact, string? encode, string? lossless)
    {
        var p = new OutputProfile { Format = f, Quality = q };
        Assert.Equal(offline, p.ToOfflineEncode());
        Assert.Equal(exact, p.IsOfflineEncodeExact);
        Assert.Equal(encode, p.EncodeToken);
        Assert.Equal(lossless, p.VideoLosslessToken);

        // The tokens parse back to the same encoder (default when null).
        Assert.True(BatchOptions.TryParse(new[] { "--mode", "slideshow", "--slideshow", "x", "--encode", encode ?? "h264hq", "--out", "a.mp4" },
            0, out var so, out var e1), e1);
        Assert.Equal(offline, so.SlideshowEncode);
        Assert.True(BatchOptions.TryParse(new[] { "--mode", "video", "--region", "Seahorse Valley", "--lossless", lossless ?? "none", "--out", "a.mp4" },
            0, out var vo, out var e2), e2);
        Assert.Equal(lossless switch { "h264" => BatchLossless.LosslessH264Mp4, "ffv1" => BatchLossless.Ffv1Mkv, _ => BatchLossless.None },
            vo.Lossless);
    }

    [Fact]
    public void Scene_export_takes_the_profile_encoder()
    {
        Assert.Equal(SceneExportEncode.Ffv1, SceneEditorViewModel.MapEncode(new OutputProfile { Format = LiveRecordingFormat.MkvFfv1 }));
        Assert.Equal(SceneExportEncode.Gif, SceneEditorViewModel.MapEncode(new OutputProfile { Format = LiveRecordingFormat.Gif }));
        Assert.Equal(SceneExportEncode.LosslessH264,
            SceneEditorViewModel.MapEncode(new OutputProfile { Quality = LiveRecordingQuality.Lossless }));
        Assert.Equal(SceneExportEncode.HighQualityH264,
            SceneEditorViewModel.MapEncode(new OutputProfile { Format = LiveRecordingFormat.WebmVp9 }));
    }

    [Fact]
    public void Summary_names_the_format_and_key_settings()
    {
        var p = new OutputProfile();
        Assert.Equal("MP4 · High · TAA 55% · iter cap Global", p.Summary);
        p.Format = LiveRecordingFormat.MkvFfv1;
        p.BandDither = true;
        p.AskOnStop = false;
        Assert.Equal("MKV lossless · TAA 55% · dither 25% · iter cap Global · auto-save", p.Summary);   // no quality for lossless
    }

    // ── Command builder seed ──────────────────────────────────────────────

    [Fact]
    public void Seed_sets_the_encode_flags_and_parks_them_outside_their_mode()
    {
        var c = new CommandComposer();
        c.Load(new[] { "--slideshow", "Demo", "--out", "a.mp4" });
        c.SeedOutput("ffv1", "ffv1");
        Assert.Contains("--encode ffv1", c.Command());
        Assert.DoesNotContain("--lossless", c.Command());   // video-only: parked
        c.Mode = BatchMode.Video;
        Assert.Contains("--lossless ffv1", c.Command());
        c.SeedOutput(null, null);                            // profile wants the defaults
        Assert.DoesNotContain("--lossless", c.Command());
        Assert.Null(c.ValueOf(BatchFlags.Encode));
    }

    [Fact]
    public void Seed_from_live_reads_the_profile_carried_by_the_seed()
    {
        var profile = new OutputProfile { Format = LiveRecordingFormat.Gif };
        var vm = new CommandBuilderViewModel((w, h) => new LiveCommandSeed(new[] { "--x", "0" }, Array.Empty<string>(), profile));
        vm.Composer.Mode = BatchMode.Slideshow;
        vm.SeedFromLiveCommand.Execute().Subscribe(_ => { });
        Assert.Equal("gif", vm.Composer.ValueOf(BatchFlags.Encode));
    }

    // ── Slideshow form ────────────────────────────────────────────────────

    [Fact]
    public void Slideshow_form_edits_video_motion_inline()
    {
        var file = new SlideshowConfigFile
        {
            ActiveName = "Zoom",
            Configs = { new SlideshowConfig { Name = "Zoom", Type = SlideshowType.Video } },
        };
        var vm = new SlideshowSettingsViewModel(file, audioReactive: false);
        Assert.Equal("Medium", vm.VideoSpeedPreset);
        vm.VideoSpeedPreset = "Fast";
        vm.VideoReverse = true;
        vm.VideoThemesPerLeg = 5;
        Assert.True(vm.IsDirty);
        vm.VideoSpeedPreset = "Custom";
        Assert.True(vm.IsCustomVideoSpeed);
        vm.VideoCustomSeconds = 42;

        vm.OkCommand.Execute().Subscribe(_ => { });
        var v = vm.Result!.Video!;
        Assert.Equal("Custom", v.SpeedPreset);
        Assert.Equal(42, v.SecondsPerLeg);   // what the --batch slideshow path reads
        Assert.True(v.Reverse);
        Assert.Equal(5, v.ThemesPerLeg);
        Assert.Equal(4.0, SlideshowSettingsViewModel.ResolveVideoSeconds("Fast", 0));   // #2082: Slow 15 / Medium 8 / Fast 4
    }

    // ── Editor ────────────────────────────────────────────────────────────

    [Fact]
    public void Editor_adds_duplicates_renames_and_commits_in_one_step()
    {
        var vm = new OutputProfileEditorViewModel();
        Assert.Equal("Default", vm.SelectedName);
        Assert.False(vm.CanDelete);

        vm.DuplicateCommand.Execute().Subscribe(_ => { });
        Assert.Equal("Default copy", vm.ProfileName);
        vm.ProfileName = "4K archive";
        vm.FormatIndex = 3;   // MKV FFV1
        Assert.False(vm.IsQualityApplicable);
        vm.Record = true;
        Assert.Contains("MKV lossless", vm.Summary);

        vm.NewCommand.Execute().Subscribe(_ => { });
        vm.ProfileName = "default";                 // clash
        Assert.True(vm.HasError);
        Assert.False(vm.Commit());
        Assert.Equal(new[] { "Default" }, OutputProfileStore.Names);   // nothing written
        vm.DeleteCommand.Execute().Subscribe(_ => { });
        Assert.False(vm.HasError);

        vm.SelectedName = "4K archive";
        Assert.True(vm.Commit());
        Assert.Equal(new[] { "Default", "4K archive" }, OutputProfileStore.Names);
        Assert.Equal("4K archive", OutputProfileStore.Current.Name);
        Assert.True(OutputProfileStore.Current.Record);
    }

    [Fact]
    public void Editor_warns_when_the_offline_encoders_fall_back()
    {
        var vm = new OutputProfileEditorViewModel();
        Assert.False(vm.HasOfflineNote);
        vm.FormatIndex = 1;   // H.265
        Assert.True(vm.HasOfflineNote);
        Assert.Contains("H.264", vm.OfflineNote);
    }

    // ── Every tool shows the shared line; Video Settings is gone ──────────

    [Fact]
    public void Profile_line_lists_names_before_binding_and_keeps_the_same_list()
    {
        // A ComboBox bound to an empty ItemsSource drops its SelectedItem: the
        // line showed a blank profile name until one was picked again.
        var model = new FracturingFog.UI.Avalonia.Controls.OutputProfileLineModel();
        Assert.Equal(new[] { "Default" }, model.Names);
        Assert.Equal("Default", model.SelectedName);

        var list = model.Names;
        OutputProfileStore.Put(new OutputProfile { Name = "Clips" }, select: true);
        OutputProfileStore.Rename("Default", "Main");
        model.Refresh();

        Assert.Same(list, model.Names);
        Assert.Equal(OutputProfileStore.Names, model.Names);
        Assert.Equal("Clips", model.SelectedName);
    }

    [Fact]
    public void Every_video_path_uses_the_profile_line_and_video_settings_is_retired()
    {
        string slideshow = Repo("UI.Avalonia", "Views", "SlideshowSettingsView.axaml");
        Assert.Contains("<c:OutputProfileLine ShowRecord=\"True\"", slideshow);
        Assert.DoesNotContain("OfflineEncode", slideshow);   // every slideshow type records live (all formats)
        Assert.DoesNotContain("RecordSlideshow", slideshow);
        Assert.DoesNotContain("EditVideoSettingsCommand", slideshow);
        Assert.Contains("ItemsSource=\"{Binding SpeedChips}\"", slideshow);   // #2082: speed chips drive VideoSpeedPreset

        Assert.Contains("<c:OutputProfileLine />", Repo("UI.Avalonia", "Views", "ControlCenterSections", "CaptureSectionView.axaml"));
        // #2078 — the scene export moved to its own Render video window.
        string scene = Repo("UI.Avalonia", "Views", "SceneRenderVideoView.axaml");
        Assert.Contains("<controls:OutputProfileLine OfflineEncode=\"True\" />", scene);
        Assert.DoesNotContain("SelectedEncode", scene);
        Assert.DoesNotContain("SelectedEncode", Repo("UI.Avalonia", "Views", "SceneEditorView.axaml"));

        string dialogs = Repo("Hosting", "AvaloniaDialogs.cs");
        Assert.Contains("<c:OutputProfileLine ShowRecord=\"True\"", Repo("UI.Avalonia", "Views", "VideoZoomView.axaml"));   // #2083 form
        Assert.DoesNotContain("s_videoDialogRecord", dialogs);
        Assert.DoesNotContain("ShowVideoSettingsAsync", dialogs);
        Assert.False(File.Exists(Path.Combine(ParamFormXaml.RepoRoot(), "UI.Avalonia", "Views", "VideoSettingsView.axaml")));

        string shell = Repo("UI.Avalonia", "ViewModels", "ShellViewModel.cs");
        Assert.Contains("Record = prof.Record,", shell);                     // video slideshow records per the profile
        // Image / Animation slideshows record with the instant recorder from the first
        // slide (holds + animation, profile fps), not the old cross-fade frame sink.
        Assert.Contains("_slideshowRecordPending = _slideshow != null && OutputProfileStore.Current.Record;", shell);
        Assert.Contains("_slideshow.LegShown += (_, _) => OnSlideshowLegShown();", shell);
        Assert.DoesNotContain("FrameSink", shell);
        Assert.DoesNotContain("FrameSink", Repo("UI.Avalonia", "Slideshow", "SlideshowEngine.cs"));
        Assert.DoesNotContain("ShowSlideshowRecordingPromptAsync", dialogs);
    }
}
