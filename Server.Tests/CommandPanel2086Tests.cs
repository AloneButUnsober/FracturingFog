// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2086 — Command panel redesign: pasted commands split back into arguments for
// every shell (the inverse of ShellQuoting), the batch progress line, and the
// view model's search, Set only, tokens, jumps, checks with fixes and paste-to-parse.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive.Linq;

using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class CommandPanel2086Tests
{
    public static IEnumerable<object[]> Shells()
        => new[] { CommandShell.PowerShell, CommandShell.Cmd, CommandShell.Bash }.Select(s => new object[] { s });

    private static readonly string[][] TrickyArgs =
    {
        new[] { "--width", "640", "--out", @"C:\renders\my zoom.png" },
        new[] { "--theme", "Fire & Ice", "--region", "Bob's \"best\" spiral" },
        new[] { "--param", "UserEquationSource=z*z + c", "--out", @"C:\out dir\" },
        new[] { "--region", "cost $5 `tick` ;semi|pipe", "--out", "" },
        new[] { "--theme", "smart \u201Cquotes\u201D", "--region", @"back\\slash\""quote" },
    };

    [Theory]
    [MemberData(nameof(Shells))]
    public void A_copied_command_splits_back_into_its_arguments(CommandShell shell)
    {
        foreach (var args in TrickyArgs)
        {
            foreach (var exe in new[] { "FracturingFog", @"C:\Program Files\Fracturing Fog\FracturingFog.exe" })
            {
                string line = ShellQuoting.Join(exe, args, shell);
                Assert.Equal(args, CommandLineSplitter.BatchArgs(line, shell));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Shells))]
    public void A_saved_script_parses_back(CommandShell shell)
    {
        var args = new[] { "--width", "800", "--out", "C:/r/a b.png", "--theme", "Fire" };
        string script = ShellQuoting.Script(ShellQuoting.Join("FracturingFog", args, shell), shell);
        Assert.Equal(args, CommandLineSplitter.BatchArgs(script, shell));
    }

    [Fact]
    public void Continuations_and_bare_argument_lists_parse()
    {
        Assert.Equal(new[] { "--width", "640", "--height", "480" },
            CommandLineSplitter.BatchArgs("FracturingFog --batch \\\n  --width 640 \\\n  --height 480", CommandShell.Bash));
        Assert.Equal(new[] { "--width", "640", "--height", "480" },
            CommandLineSplitter.BatchArgs("FracturingFog --batch `\r\n --width 640 `\r\n --height 480", CommandShell.PowerShell));
        Assert.Equal(new[] { "--width", "640", "--height", "480" },
            CommandLineSplitter.BatchArgs("FracturingFog --batch ^\r\n --width 640 ^\r\n --height 480", CommandShell.Cmd));
        // No --batch: a leading executable is dropped, a bare list is kept.
        Assert.Equal(new[] { "--width", "640" }, CommandLineSplitter.BatchArgs("ff.exe --width 640", CommandShell.Cmd));
        Assert.Equal(new[] { "--width", "640" }, CommandLineSplitter.BatchArgs("--width 640", CommandShell.Bash));
    }

    [Fact]
    public void The_batch_progress_line_reads_as_fraction_frames_and_eta()
    {
        Assert.True(BatchProgressLine.TryParse(
            "Frames [#############-------------------]  42.0%  elapsed 00:12  eta 00:17  frame 21/50  zoom 1.2e3", out var p));
        Assert.Equal("Frames", p!.Label);
        Assert.Equal(0.42, p.Fraction, 9);
        Assert.Equal("00:17", p.Eta);
        Assert.Equal(21, p.Frame);
        Assert.Equal(50, p.Frames);
        Assert.Contains("frame 21/50", p.Summary);

        Assert.True(BatchProgressLine.TryParse("Encode [################################] 100.0%  elapsed 01:02  eta 00:00", out var e));
        Assert.Equal(1.0, e!.Fraction);
        Assert.Null(e.Frame);
        Assert.False(BatchProgressLine.TryParse("Rendering 640x480 Mandelbrot…", out _));
    }

    [Fact]
    public void Run_area_follows_the_progress_output()
    {
        var vm = new CommandBuilderViewModel();
        Assert.False(vm.HasRunProgress);
        vm.ReadProgress("Frames [####----------------------------]  12.5%  elapsed 00:01  eta 00:07  frame 5/40");
        Assert.Equal(0.125, vm.RunProgress, 9);
        Assert.Contains("frame 5/40", vm.RunProgressText);
        vm.ReadProgress("some other line");
        Assert.Equal(0.125, vm.RunProgress, 9);
    }

    // ── Search, Set only ────────────────────────────────────────────────────

    [Fact]
    public void Search_matches_name_alias_help_and_choices()
    {
        var vm = new CommandBuilderViewModel();
        vm.FlagSearch = "ior";
        Assert.True(vm.IsFiltering);
        Assert.Equal(vm.RowFor(BatchFlags.Ior)!.IsVisible, vm.RowFor(BatchFlags.Ior)!.IsShownWide);
        Assert.False(vm.RowFor(BatchFlags.Height)!.IsShownWide);

        vm.FlagSearch = "-w";   // alias of --width
        Assert.True(vm.RowFor(BatchFlags.Width)!.IsShownWide);

        vm.FlagSearch = "refraction";   // help text of --ior
        var ior = vm.RowFor(BatchFlags.Ior)!;
        Assert.Equal(ior.IsVisible, ior.IsShownWide);
        Assert.False(vm.RowFor(BatchFlags.Width)!.IsShownWide);

        vm.FlagSearch = "halftone";   // a choice of --qr-style
        Assert.True(vm.RowFor(BatchFlags.QrStyle)!.IsShownWide);

        vm.FlagSearch = "zzzz-nothing";
        Assert.True(vm.HasNoMatches);
        vm.FlagSearch = "";
        Assert.False(vm.IsFiltering);
    }

    [Fact]
    public void Set_only_keeps_the_rows_that_were_set_until_toggled()
    {
        var vm = new CommandBuilderViewModel();
        vm.RowFor(BatchFlags.Width)!.Value = "800";
        vm.SetOnly = true;
        Assert.True(vm.RowFor(BatchFlags.Width)!.IsShownWide);
        Assert.True(vm.RowFor(BatchFlags.Out)!.IsShownWide);
        Assert.False(vm.RowFor(BatchFlags.Height)!.IsShownWide);
        Assert.Equal($"Set only ({vm.SetFlagCount})", vm.SetOnlyLabel);

        // Clearing while typing does not make the row vanish…
        vm.RowFor(BatchFlags.Width)!.Value = "";
        Assert.True(vm.RowFor(BatchFlags.Width)!.IsShownWide);
        // …until the filter is applied again.
        vm.SetOnly = false;
        vm.SetOnly = true;
        Assert.False(vm.RowFor(BatchFlags.Width)!.IsShownWide);
    }

    [Fact]
    public void Typing_includes_a_flag_and_clear_removes_it()
    {
        var vm = new CommandBuilderViewModel();
        var w = vm.RowFor(BatchFlags.Width)!;
        w.Value = "1024";
        Assert.True(w.IsSelected);
        Assert.Contains("--width 1024", vm.CommandText);
        Assert.True(w.Group.SetCount >= 1);
        w.ClearCommand.Execute().Subscribe();
        Assert.False(w.IsSelected);
        Assert.DoesNotContain("--width", vm.CommandText);

        var choice = vm.AllRows.First(r => r.IsChoice && r.IsVisible && !r.IsSelected);
        Assert.Null(choice.ChoiceValue);
        choice.ChoiceValue = choice.Choices.Last();
        Assert.True(choice.IsSelected);
        Assert.Equal(choice.Choices.Last(), choice.ChoiceValue);
    }

    // ── Tokens, jumps ────────────────────────────────────────────────────────

    [Fact]
    public void Tokens_rebuild_the_command_and_jump_to_their_rows()
    {
        var vm = new CommandBuilderViewModel { SelectedShell = CommandShell.Bash };
        vm.RowFor(BatchFlags.Width)!.Value = "1920";
        vm.RowFor(BatchFlags.Out)!.Value = "my file.png";
        Assert.Equal(vm.CommandText, string.Join(" ", vm.CommandTokens.Select(t => t.ToString())));
        var width = vm.CommandTokens.Single(t => t.Flag == BatchFlags.Width);
        Assert.Equal("1920", width.ValueText);
        Assert.Equal("'my file.png'", vm.CommandTokens.Single(t => t.Flag == BatchFlags.Out).ValueText);

        object? jumped = null;
        vm.JumpRequested += (_, item) => jumped = item;
        vm.FlagSearch = "theme";   // hides --width
        Assert.True(vm.JumpTo(BatchFlags.Width));
        Assert.Same(vm.RowFor(BatchFlags.Width), jumped);
        Assert.False(vm.IsFiltering);   // the filter hiding it was cleared
        Assert.True(vm.RowFor(BatchFlags.Width)!.IsCurrent);
        Assert.True(vm.CommandTokens.Single(t => t.Flag == BatchFlags.Width).IsCurrent);

        Assert.False(vm.JumpTo(BatchFlags.Mode));
        Assert.True(vm.HasJumpNote);
    }

    [Fact]
    public void Mode_and_shell_segments_follow_the_composer()
    {
        var vm = new CommandBuilderViewModel();
        vm.ModeItems.Single(m => m.Label == "Video").IsChecked = true;
        Assert.Equal(BatchMode.Video, vm.Composer.Mode);
        Assert.True(vm.ModeItems.Single(m => m.Label == "Video").IsChecked);
        Assert.False(vm.ModeItems.Single(m => m.Label == "Image").IsChecked);
        Assert.Equal("for Video", vm.GroupsHeader);

        vm.ShellItems.Single(s => s.Label == "Bash").IsChecked = true;
        Assert.Equal(CommandShell.Bash, vm.SelectedShell);
    }

    // ── Checks ──────────────────────────────────────────────────────────────

    [Fact]
    public void A_required_choice_is_fixed_in_one_click()
    {
        var vm = new CommandBuilderViewModel();
        vm.SelectedMode = vm.Modes.Single(m => m.Mode == BatchMode.Video);
        var period = vm.RowFor(BatchFlags.LoopPeriod)!;
        period.Value = "3";
        var check = vm.Checks.Single(c => c.Text.StartsWith(BatchFlags.LoopPeriod));
        Assert.True(check.IsWarning);
        Assert.Equal($"Set {BatchFlags.VideoMotion} loop", check.ActionLabel);
        Assert.Equal(check.ActionLabel, period.FixLabel);
        vm.CheckActionCommand.Execute(check).Subscribe();
        Assert.Equal("loop", vm.Composer.ValueOf(BatchFlags.VideoMotion));
        Assert.DoesNotContain(vm.Checks, c => c.Text.StartsWith(BatchFlags.LoopPeriod));
    }

    [Fact]
    public void A_required_flag_without_a_default_is_shown_for_typing()
    {
        var vm = new CommandBuilderViewModel();
        var ecc = vm.RowFor(BatchFlags.QrEcc)!;
        ecc.ChoiceValue = "M";
        Assert.True(vm.RowFor(BatchFlags.QrEcc)!.StatusIsWarning);
        var fix = vm.Checks.Single(c => c.Text.StartsWith(BatchFlags.QrEcc));
        Assert.Equal("Set " + BatchFlags.QrPayload, fix.ActionLabel);
        object? jumped = null;
        vm.JumpRequested += (_, item) => jumped = item;
        fix.Action!();
        Assert.True(vm.Composer.IsSelected(BatchFlags.QrPayload));
        Assert.Same(vm.RowFor(BatchFlags.QrPayload), jumped);
    }

    [Fact]
    public void The_placeholder_output_is_a_check()
    {
        var vm = new CommandBuilderViewModel();
        Assert.Contains(vm.Checks, c => c.Text.Contains("output path") && c.HasAction);
        vm.RowFor(BatchFlags.Out)!.Value = "C:/r/out.png";
        Assert.DoesNotContain(vm.Checks, c => c.Text.Contains("output path"));
    }

    // ── Paste to parse ──────────────────────────────────────────────────────

    [Theory]
    [MemberData(nameof(Shells))]
    public void A_pasted_command_loads_into_the_rows(CommandShell copiedFrom)
    {
        var source = new CommandBuilderViewModel { SelectedShell = copiedFrom };
        source.SelectedMode = source.Modes.Single(m => m.Mode == BatchMode.Video);
        source.RowFor(BatchFlags.Width)!.Value = "1280";
        source.RowFor(BatchFlags.Out)!.Value = @"C:\renders\zoom out.mp4";
        source.RowFor(BatchFlags.Theme)!.Value = "Fire & Ice";

        // Pasted into a panel set to a different shell: the right reading is still found.
        var vm = new CommandBuilderViewModel { SelectedShell = CommandShell.Bash };
        vm.ParsePastedCommand.Execute().Subscribe();
        Assert.True(vm.IsEditingCommand);
        vm.EditText = source.CommandText;
        vm.ParsePastedCommand.Execute().Subscribe();
        Assert.False(vm.IsEditingCommand);
        Assert.False(vm.ParseFailed);
        Assert.Equal(BatchMode.Video, vm.Composer.Mode);
        Assert.Equal(source.Composer.Args(), vm.Composer.Args());
    }

    [Fact]
    public void A_bad_paste_says_why_and_changes_nothing()
    {
        var vm = new CommandBuilderViewModel();
        vm.RowFor(BatchFlags.Width)!.Value = "900";
        var before = vm.Composer.Args().ToList();
        Assert.False(vm.LoadCommandLine("FracturingFog --batch --no-such-flag 3"));
        Assert.True(vm.ParseFailed);
        Assert.Contains("--no-such-flag", vm.ParseMessage);
        Assert.Equal(before, vm.Composer.Args());
    }

    [Fact]
    public void Group_badges_count_set_flags_and_flag_problems()
    {
        var vm = new CommandBuilderViewModel();
        var qr = vm.Groups.Single(g => g.Group == BatchFlagGroup.Qr);
        Assert.False(qr.HasSetCount);
        vm.RowFor(BatchFlags.QrEcc)!.ChoiceValue = "Q";
        Assert.Equal(1, qr.SetCount);
        Assert.True(qr.HasWarning);
        vm.RowFor(BatchFlags.QrPayload)!.Value = "https://example.org";
        Assert.False(qr.HasWarning);
    }
}
