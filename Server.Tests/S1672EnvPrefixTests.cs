// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1672 (epic #1667, S5) — the Command builder's environment prefix: the rendering FF_*
// switches of the live session, written per shell, read back from a pasted command,
// reported as a fidelity gap when missing, and applied by Run.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Cli;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1672EnvPrefixTests
{
    private static readonly List<EnvSetting> Env = [new("FF_GPU_PERTURB", "1"), new("FF_LA", "on")];

    [Fact]
    public void Preconditions_The_Switches_Used_Here_Affect_Rendering_Or_Not()
    {
        Assert.True(EnvVarCatalog.Find("FF_GPU_PERTURB")!.AffectsRender);
        Assert.True(EnvVarCatalog.Find("FF_LA")!.AffectsRender);
        Assert.True(EnvVarCatalog.Find("FF_GPU_ADAPTER")!.AffectsRender);
        Assert.False(EnvVarCatalog.Find("FF_VULKAN_MEMORY")!.AffectsRender);
    }

    [Fact]
    public void Live_Takes_Only_The_Set_Rendering_Switches()
    {
        var vars = new Dictionary<string, string> { ["FF_LA"] = "on", ["FF_GPU_PERTURB"] = "1", ["FF_VULKAN_MEMORY"] = "host", ["FF_GPU_LA"] = "" };
        var live = EnvPrefix.Live(n => vars.GetValueOrDefault(n));
        Assert.Equal(Env, live);   // catalog order; the non-rendering and empty ones are left out
    }

    [Theory]
    [InlineData(CommandShell.PowerShell, "$env:FF_GPU_PERTURB='1'; $env:FF_LA='on'; FracturingFog.exe --batch --mode poster")]
    [InlineData(CommandShell.Cmd, "set \"FF_GPU_PERTURB=1\" && set \"FF_LA=on\" && FracturingFog.exe --batch --mode poster")]
    [InlineData(CommandShell.Bash, "FF_GPU_PERTURB=1 FF_LA=on FracturingFog.exe --batch --mode poster")]
    public void Each_Shell_Writes_The_Prefix_And_Reads_It_Back(CommandShell shell, string expected)
    {
        string line = ShellQuoting.Join("FracturingFog.exe", ["--mode", "poster"], shell, Env);
        Assert.Equal(expected, line);
        Assert.Equal(Env, EnvPrefix.Parse(line, shell));
        Assert.Equal(["--mode", "poster"], CommandLineSplitter.BatchArgs(line, shell));   // args unaffected
        // A saved script reads back too.
        string script = ShellQuoting.Script(line, shell);
        Assert.Equal(Env, EnvPrefix.Parse(script, shell));
        Assert.Equal(["--mode", "poster"], CommandLineSplitter.BatchArgs(script, shell));
    }

    [Theory]
    [InlineData(CommandShell.PowerShell)]
    [InlineData(CommandShell.Bash)]
    [InlineData(CommandShell.Cmd)]
    public void A_Value_With_Spaces_And_Quotes_Round_Trips(CommandShell shell)
    {
        // An adapter name is free text.
        List<EnvSetting> env = [new("FF_GPU_ADAPTER", shell == CommandShell.Cmd ? "RTX 5080 (main)" : "Bob's RTX 5080")];
        string line = ShellQuoting.Join(@"C:\Program Files\FF\FracturingFog.exe", ["--mode", "poster"], shell, env);
        Assert.Equal(env, EnvPrefix.Parse(line, shell));
        Assert.Equal(["--mode", "poster"], CommandLineSplitter.BatchArgs(line, shell));
    }

    [Fact]
    public void Parse_Skips_Unknown_Names_And_Keeps_The_Last_Value()
    {
        var env = EnvPrefix.Parse("FF_" + "NOT_A_SWITCH=1 FF_LA=off FF_LA=on ./FracturingFog --batch", CommandShell.Bash);
        Assert.Equal([new EnvSetting("FF_LA", "on")], env);
        Assert.Empty(EnvPrefix.Parse("FracturingFog.exe --batch --mode poster", CommandShell.PowerShell));
        Assert.Equal("", EnvPrefix.Format([], CommandShell.Cmd));
    }

    [Fact]
    public void Gaps_Name_A_Missing_Or_Different_Switch()
    {
        Assert.Empty(EnvPrefix.Gaps(Env, Env));
        var gaps = EnvPrefix.Gaps(Env, [new("FF_LA", "off")]);
        Assert.Equal(2, gaps.Count);
        Assert.Contains(gaps, g => g.StartsWith("FF_GPU_PERTURB=1 is set in this session", StringComparison.Ordinal));
        Assert.Contains(gaps, g => g.StartsWith("FF_LA is on in this session but off", StringComparison.Ordinal));
        Assert.Empty(EnvPrefix.Gaps(null, []));   // live state unknown
    }

    [Fact]
    public void Builder_Report_Carries_The_Environment_And_DetectGaps_Checks_It()
    {
        var snap = new BatchCommandSnapshot { Environment = Env, LiveEnvironment = Env, ThemeName = "Ember" };
        var report = BatchCommandBuilder.BuildWithReport(snap);
        Assert.Equal(Env, report.Environment);
        Assert.DoesNotContain(report.Gaps, g => g.Contains("FF_", StringComparison.Ordinal));

        var dropped = new BatchCommandSnapshot { Environment = [], LiveEnvironment = Env, ThemeName = "Ember" };
        Assert.Equal(2, BatchCommandBuilder.DetectGaps(dropped).Count(g => g.Contains("FF_", StringComparison.Ordinal)));
    }

    [Fact]
    public void Panel_Seeds_The_Prefix_Reads_It_From_A_Paste_And_Flags_A_Missing_One()
    {
        var vm = new CommandBuilderViewModel(
            liveSeed: (_, _) => new LiveCommandSeed(["--mode", "poster"], [], null, Env),
            liveEnvironment: () => Env)
        { SelectedShell = CommandShell.Bash };
        vm.SeedFromLiveCommand.Execute().Subscribe();
        Assert.Equal(Env, vm.EnvironmentPrefix);
        Assert.StartsWith("FF_GPU_PERTURB=1 FF_LA=on ", vm.CommandText);
        // The command box draws tokens, not CommandText: the prefix must be among them.
        var envTokens = vm.CommandTokens.Where(k => k.Kind == CommandTokenKind.Environment).Select(k => k.FlagText).ToList();
        Assert.Equal(["FF_GPU_PERTURB=1", "FF_LA=on"], envTokens);
        Assert.Equal(CommandTokenKind.Environment, vm.CommandTokens[0].Kind);
        Assert.Equal(CommandTokenKind.Executable, vm.CommandTokens[2].Kind);
        vm.SelectedShell = CommandShell.PowerShell;
        Assert.Equal("$env:FF_GPU_PERTURB='1';", vm.CommandTokens[0].FlagText);
        vm.SelectedShell = CommandShell.Bash;
        Assert.False(vm.HasGaps);

        string copied = vm.CommandText;
        vm.ResetCommand.Execute().Subscribe();
        Assert.Empty(vm.EnvironmentPrefix);
        Assert.DoesNotContain(vm.CommandTokens, k => k.Kind == CommandTokenKind.Environment);
        Assert.DoesNotContain("FF_", vm.CommandText);

        Assert.True(vm.LoadCommandLine(copied));   // round trip through the panel
        Assert.Equal(Env, vm.EnvironmentPrefix);
        Assert.False(vm.HasGaps);
        Assert.Equal(copied, vm.CommandText);

        Assert.True(vm.LoadCommandLine("FracturingFog --batch --mode poster"));
        Assert.Empty(vm.EnvironmentPrefix);
        Assert.True(vm.HasGaps);
        Assert.Contains("FF_GPU_PERTURB=1", vm.GapWarning);
    }

    [Fact]
    public void Run_Sets_The_Prefix_And_Drops_Other_Rendering_Switches()
    {
        var target = new Dictionary<string, string?>
        {
            ["FF_GPU_LA"] = "1",            // rendering, not in the command: removed
            ["FF_VULKAN_MEMORY"] = "host",  // not rendering: kept
            ["PATH"] = "x",
        };
        BatchProcessRunner.ApplyEnvironment(target, Env);
        Assert.False(target.ContainsKey("FF_GPU_LA"));
        Assert.Equal("host", target["FF_VULKAN_MEMORY"]);
        Assert.Equal("1", target["FF_GPU_PERTURB"]);
        Assert.Equal("on", target["FF_LA"]);
        Assert.Equal("x", target["PATH"]);
    }
}
