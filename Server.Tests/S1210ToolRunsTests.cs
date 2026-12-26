// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1210 — the Command panel's benchmark and test-suite commands.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reactive.Linq;
using System.Threading.Tasks;

using FracturingFog.Abstractions;
using FracturingFog.Cli;
using FracturingFog.UI.Avalonia.ViewModels;

using Xunit;

namespace FracturingFog.Server.Tests;

public class S1210ToolRunsTests
{
    private static readonly string Src = Path.Combine(Path.GetTempPath(), "src");
    private static readonly string Out = Path.Combine(Path.GetTempPath(), "my reports");

    private static ToolRunPlan Build(ToolRunKind kind, string folder = "", string filter = "", string equation = "z^2 + c", bool keep = false, bool source = true)
        => ToolRuns.Build(kind, "FF.exe", source ? Src : null, folder, filter, equation, keep);

    [Fact]
    public void Benchmarks_PutTheirReportInTheChosenFolder()
    {
        Assert.Equal(["--bench", "--filter", "*MandelbrotBench*", "--artifacts", Out], Build(ToolRunKind.FullBenchmark, Out).Args);
        Assert.Equal(["--bench", "--filter", "*Gpu*"], Build(ToolRunKind.FullBenchmark, filter: "*Gpu*").Args);
        Assert.Equal(["--gentestbench", "--out", Out], Build(ToolRunKind.QuickBenchmark, Out).Args);
        Assert.Equal(["--benchmark", "--equation", "z^2 + c", "--out", Out], Build(ToolRunKind.EquationBenchmark, Out).Args);
        Assert.NotEmpty(Build(ToolRunKind.EquationBenchmark, equation: " ").Error);
        Assert.Equal("", Build(ToolRunKind.QuickBenchmark, source: false).Error);
    }

    [Theory]
    [InlineData(ToolRunKind.FastTests, "", "Speed!=Slow")]
    [InlineData(ToolRunKind.FastTests, "Help", "(Speed!=Slow)&(FullyQualifiedName~Help)")]
    [InlineData(ToolRunKind.SlowTests, "Name~A|Name~B", "(Speed=Slow)&(Name~A|Name~B)")]
    [InlineData(ToolRunKind.AllTests, "Help", "FullyQualifiedName~Help")]
    [InlineData(ToolRunKind.AllTests, "", null)]
    public void Tests_CombineTheSetWithTheTypedFilter(ToolRunKind kind, string typed, string? expected)
    {
        var args = Build(kind, filter: typed).Args.ToList();
        int at = args.IndexOf("--filter");
        Assert.Equal(expected, at < 0 ? null : args[at + 1]);
    }

    [Fact]
    public void Tests_KeepTheirFilesUnderTheReportFolder_AndNeedTheSource()
    {
        var plan = Build(ToolRunKind.AllTests, Out, keep: true);
        Assert.Equal("dotnet", plan.Executable);
        Assert.Equal([new EnvSetting("FF_TEST_DATA_DIR", Path.Combine(Out, "test-files"))], plan.Environment);
        Assert.Contains("--results-directory", plan.Args);
        Assert.Empty(Build(ToolRunKind.AllTests, Out).Environment);
        Assert.NotEmpty(Build(ToolRunKind.AllTests, keep: true).Error);
        Assert.NotEmpty(Build(ToolRunKind.AllTests, "relative", keep: true).Error);
        foreach (var kind in Enum.GetValues<ToolRunKind>().Where(ToolRuns.NeedsSource))
            Assert.NotEmpty(Build(kind, Out, source: false).Error);
    }

    [Fact]
    public void PictureCheck_NeverRecords_AndDoesNotRebuildTheRunningProgram()
    {
        Assert.Equal(["run", "--project", Path.Combine(Src, "Tools", "VisualRegression"), "--", "verify", "--out", Out],
            Build(ToolRunKind.PictureCheck, Out).Args);
        string running = Path.Combine(Src, "bin", "Release", "net10.0-windows", "FF.exe");
        Assert.Equal("--no-build", ToolRuns.Build(ToolRunKind.PictureCheck, running, Src).Args[^1]);
    }

    [Theory]
    [InlineData(CommandShell.PowerShell)]
    [InlineData(CommandShell.Cmd)]
    [InlineData(CommandShell.Bash)]
    public void CommandLine_ReadsBackAsTheSameArguments(CommandShell shell)
    {
        var plan = Build(ToolRunKind.FastTests, Out, "Help");
        string line = plan.CommandLine(shell);
        Assert.DoesNotContain("--batch", line);
        Assert.Contains(ShellQuoting.Quote("(Speed!=Slow)&(FullyQualifiedName~Help)", shell), line);
        Assert.Contains(ShellQuoting.Quote(Out, shell), line);
    }

    [Fact]
    public void SourceIsFoundAboveTheTests()
        => Assert.True(File.Exists(Path.Combine(ToolRuns.FindSource(AppContext.BaseDirectory)!, "FracturingFogCLD.sln")));

    [Fact]
    public void DataRootOfThisRun_FollowsTheVariable()
    {
        string? keep = Environment.GetEnvironmentVariable(ToolRuns.TestDataVariable);
        string parent = string.IsNullOrWhiteSpace(keep) ? Path.Combine(Path.GetTempPath(), "FracturingFog.Tests") : keep;
        Assert.StartsWith(Path.GetFullPath(parent), Path.GetFullPath(AppDataPaths.Root), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Panel_ShowsWhatEachRunNeeds_AndCopiesInTheChosenShell()
    {
        var copied = new List<string>();
        var builder = new CommandBuilderViewModel(copy: copied.Add);
        var vm = builder.Tools;
        vm.ProgramPath = () => Path.Combine(Path.GetTempPath(), "a b", "FF.exe");
        vm.SourcePath = () => null;
        vm.FolderRequested = () => Task.FromResult<string?>(Out);
        await vm.BrowseCommand.Execute();
        Assert.Equal(Out, vm.Folder);

        vm.Selected = vm.Options.Single(o => o.Kind == ToolRunKind.FastTests);
        Assert.True(vm.ShowsKeepFiles && vm.ShowsFilter && vm.HasNote);
        Assert.Equal("", vm.CommandText);
        Assert.False(await vm.RunCommand.CanExecute.FirstAsync());

        vm.Selected = vm.Options.Single(o => o.Kind == ToolRunKind.EquationBenchmark);
        Assert.True(vm.ShowsEquation && !vm.ShowsKeepFiles && !vm.ShowsFilter);
        Assert.True(await vm.RunCommand.CanExecute.FirstAsync());
        builder.SelectedShell = CommandShell.PowerShell;
        await vm.CopyCommand.Execute();
        Assert.StartsWith("& ", Assert.Single(copied));
        Assert.Equal(Enum.GetValues<ToolRunKind>().Length, vm.Options.Select(o => o.Kind).Distinct().Count());
    }

    [Fact]
    public void ATestRun_PrintsEachTest_AndTheCountFollows()
    {
        Assert.Contains("console;verbosity=normal", Build(ToolRunKind.FastTests).Args);

        var now = new DateTime(2026, 12, 26, 16, 5, 9);
        var p = new FracturingFog.UI.Avalonia.Services.TestRunProgress();
        Assert.True(p.Take("  Passed FracturingFog.Server.Tests.AbcTests.Draws(kind: \"a.b\", n: 5) [2 s]", now, out _, out bool keep));
        Assert.False(keep);   // a passed test's line stays out of the log
        Assert.True(p.Take("  Failed FracturingFog.Server.Tests.AbcTests.Reads [< 1 ms]", now, out string status, out keep));
        Assert.True(keep);
        Assert.Equal("Running… 2 tests done, 1 failed. Last one at 16:05:09: AbcTests.Reads", status);
        Assert.True(p.Take("  Skipped FracturingFog.Server.Tests.AbcTests.Waits [1 ms]", now, out _, out keep) && keep);
        foreach (string other in new[] { "", "Passed!  - Failed:     0, Passed:     6", "     Passed: 14287", "[xUnit.net 00:16:18.40]     A.B [FAIL]", "   Assert.True() Failure" })
            Assert.False(p.Take(other, now, out _, out _), other);
        Assert.Equal((1, 1, 1), (p.Passed, p.Failed, p.Skipped));
    }

    [Fact]
    public async Task Panel_RunsAndShowsTheOutput()
    {
        var vm = new ToolRunViewModel { ProgramPath = () => "dotnet", Folder = "" };
        await vm.RunCommand.Execute();   // dotnet --gentestbench: not a dotnet command, so it reports and fails
        Assert.Contains("gentestbench", vm.Log);
        Assert.StartsWith("Finished with failures", vm.Status);
        Assert.False(vm.IsRunning);
    }
}
