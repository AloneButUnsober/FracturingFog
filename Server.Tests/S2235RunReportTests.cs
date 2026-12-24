// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2235 — where the run report and the convergence check are used: the batch flags and the command that repeats them, the
// file beside a picture, the live host and the Reliability panel.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog;
using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Imaging;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.ViewState;

using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2235RunReportFlagTests
{
    private static readonly string[] Still = { BatchFlags.Fractal, "HenonHeilesBasins", "--x", "0", "--y", "0", "--zoom", "1", "--out", "o.png" };

    private static BatchOptions? Parse(out string? error, params string[] more)
        => BatchOptions.TryParse(Still.Concat(more).ToArray(), 0, out var o, out error) ? o : null;

    [Theory]
    [InlineData("on", 0, "on", "full")]
    [InlineData("OFF", 2000, "off", "2000")]
    [InlineData("out/Run.json", 100, "out/Run.json", "100")]
    public void The_Flags_Parse_And_The_Command_Repeats_Them(string report, int launches, string wantReport, string wantCheck)
    {
        var o = Parse(out string? e, BatchFlags.RunReport, report, BatchFlags.ConvergenceCheck, launches == 0 ? "Full" : wantCheck);
        Assert.True(o != null, e);
        Assert.Equal((wantReport, launches), (o!.RunReport, o.ConvergenceCheck));
        var line = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot
        {
            Fractal = FractalType.HenonHeilesBasins, Zoom = 1, RunReport = o.RunReport, ConvergenceCheck = o.ConvergenceCheck,
        });
        Assert.Empty(line.Gaps);
        Assert.Contains(wantCheck, line.Args);
        Assert.True(BatchOptions.TryParse(line.Args.ToArray(), 0, out var again, out e), e);
        Assert.Equal((wantReport, launches), (again!.RunReport, again.ConvergenceCheck));
    }

    [Fact]
    public void Without_The_Flags_Nothing_Is_Said()
    {
        var o = Parse(out _)!;
        Assert.Null(o.RunReport);
        Assert.Null(o.ConvergenceCheck);
        var args = BatchCommandBuilder.BuildWithReport(new BatchCommandSnapshot { Fractal = FractalType.HenonHeilesBasins, Zoom = 1 }).Args;
        Assert.DoesNotContain(BatchFlags.RunReport, args);
        Assert.DoesNotContain(BatchFlags.ConvergenceCheck, args);
    }

    [Theory]
    [InlineData(BatchFlags.RunReport, "run.txt", ".json")]
    [InlineData(BatchFlags.ConvergenceCheck, "12", "at least 100")]
    [InlineData(BatchFlags.ConvergenceCheck, "all", "full")]
    [InlineData(BatchFlags.ConvergenceCheck, "-5", "full")]
    public void Bad_Values_Are_Refused(string flag, string value, string says)
    {
        Assert.Null(Parse(out string? e, flag, value));
        Assert.Contains(says, e);
    }

    [Theory]
    [InlineData(BatchFlags.RunReport, "on")]
    [InlineData(BatchFlags.ConvergenceCheck, "full")]
    public void They_Are_For_Stills(string flag, string value)
    {
        Assert.Null(Parse(out string? e, "--mode", "video", flag, value));
        Assert.Contains($"{flag} is image mode only", e);
    }

    [Fact]
    public void A_File_That_Is_Not_A_Run_Report_Is_Left_Alone()
    {
        string dir = Path.Combine(Path.GetTempPath(), "ff-2235-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string picture = Path.Combine(dir, "a.png"), beside = Path.Combine(dir, "a.report.json");
            var r = new RunReport("HenonHeilesBasins", 4, 3, 0, 0, 1);
            Assert.Equal(beside, RunReportBuilder.SaveBeside(r, picture, out string? why));
            Assert.Null(why);
            Assert.Equal(beside, RunReportBuilder.SaveBeside(r with { Width = 8 }, picture, out _));   // its own file is replaced
            using (var doc = JsonDocument.Parse(File.ReadAllText(beside)))
                Assert.Equal((8, "a.png"), (doc.RootElement.GetProperty("width").GetInt32(), doc.RootElement.GetProperty("picture").GetString()));
            File.WriteAllText(beside, "my notes");
            Assert.Null(RunReportBuilder.SaveBeside(r, picture, out why));
            Assert.Contains("not a run report", why);
            Assert.Equal("my notes", File.ReadAllText(beside));
            Assert.Null(RunReportBuilder.SaveBeside(r, Path.Combine(dir, "gone", "b.png"), out why));   // never an exception
            Assert.NotNull(why);
        }
        finally { Directory.Delete(dir, true); }
    }
}

[Collection(LiveRenderHostCollection.Name)]
public sealed class S2235ReliabilityPanelTests
{
    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] c, int w, int h) { }
        public void Render() { }
        public void Resize(int w, int h) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    private static bool WaitFor(Func<bool> done)
    {
        for (int i = 0; i < 600; i++) { if (done()) return true; Thread.Sleep(50); }
        return done();
    }

    [Fact]
    public async Task The_Live_Frame_Has_A_Report_And_Keeps_Its_Check_Until_The_View_Changes()
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.First(r => r.Name == "Henon-Heiles - Exit Basins");
        var p = new FractalParameters { HenonHeilesTolerance = 1e-6 };
        region.Params?.ApplyTo(p);
        p.HenonHeilesTolerance = 1e-6;
        const int W = 160, H = 120;
        var vs = new FractalViewState
        {
            FractalType = FractalType.HenonHeilesBasins, CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom, FractalParameters = p,
        };
        using var host = new FractalRenderHost(new NullRenderer(), vs, W, H, ColorPalette.BuiltIns[0]) { UseGpuCompute = false };
        host.Trigger();
        Assert.True(WaitFor(() => host.LastRunReport != null), "a frame has its report");
        var run = host.LastRunReport!;
        Assert.Equal((W, H, "HenonHeilesBasins", 1e-6, "CPU", "fp64"), (run.Width, run.Height, run.Fractal, run.Integrator!.Tolerance, run.Device, run.Precision));
        Assert.True(run.Trust!.Pixels > 1000);
        Assert.Equal("energy", Assert.Single(run.Drifts).Of);
        Assert.Null(run.Convergence);

        var before = (RunDiagnostics.Current, RunDiagnostics.Check);
        RunDiagnostics.Current = () => host.LastRunReport;
        RunDiagnostics.Check = host.CheckConvergence;
        try
        {
            var type = FractalType.HenonHeilesBasins;
            var vm = new ReliabilityViewModel(() => type, () => p);
            Assert.True(vm.Applies);
            vm.Show(run);
            Assert.Contains("tolerance 1.0e-6", vm.Text);
            await vm.CheckOrCancel();
            vm.Show(host.LastRunReport);
            Assert.False(vm.Busy);
            Assert.Equal("", vm.Note);
            var c = host.LastRunReport!.Convergence!;
            Assert.True(c.Checked > 1000);
            Assert.Contains(c.Headline, vm.Text);

            int seen = 0;
            void Count(RunReport? _) => Interlocked.Increment(ref seen);
            RunDiagnostics.Published += Count;
            try
            {
                host.Trigger();   // the same view again: the check still holds
                Assert.True(WaitFor(() => Volatile.Read(ref seen) > 0));
                Assert.Equal(c, host.LastRunReport!.Convergence);
                vs.CenterX += 0.05;
                host.Trigger();
                Assert.True(WaitFor(() => host.LastRunReport is { Convergence: null } r && r.CenterX == vs.CenterX), "another view, no check");
                p.HenonHeilesTolerance = 1e-7;
                host.Trigger();
                Assert.True(WaitFor(() => host.LastRunReport!.Integrator!.Tolerance == 1e-7));
                vs.FractalType = FractalType.Mandelbrot;
                host.Trigger();
                Assert.True(WaitFor(() => host.LastRunReport == null), "a type without trajectories has none");
            }
            finally { RunDiagnostics.Published -= Count; }
            type = FractalType.Mandelbrot;
            Assert.False(vm.Applies);
        }
        finally { (RunDiagnostics.Current, RunDiagnostics.Check) = before; }
    }

    [Fact]
    public async Task The_Panel_Cancels_And_Says_Why_There_Are_No_Figures()
    {
        var before = (RunDiagnostics.Current, RunDiagnostics.Check);
        var p = new FractalParameters();
        var vm = new ReliabilityViewModel(() => FractalType.HenonHeilesBasins, () => p);
        try
        {
            RunDiagnostics.Current = null;
            RunDiagnostics.Check = null;
            await vm.CheckOrCancel();
            Assert.Contains("No render host", vm.Note);
            RunDiagnostics.Check = async (_, ct) => { await Task.Delay(Timeout.Infinite, ct); return ConvergenceReport.None(""); };
            var running = vm.CheckOrCancel();
            Assert.Equal((true, "Cancel"), (vm.Busy, vm.CheckText));
            await vm.CheckOrCancel();
            await running;
            Assert.Equal((false, "Check convergence", "Check cancelled."), (vm.Busy, vm.CheckText, vm.Note));
            RunDiagnostics.Check = (_, _) => Task.FromResult(ConvergenceReport.None("a map has no steps"));
            await vm.CheckOrCancel();
            Assert.Equal("a map has no steps", vm.Note);
            RunDiagnostics.Check = (_, _) => throw new InvalidOperationException("no luck");
            await vm.CheckOrCancel();
            Assert.Contains("no luck", vm.Note);
            vm.Reload();
            Assert.False(vm.HasNote);
            vm.Show(new RunReport("ThreeBodyBasins", 4, 3, 0, 0, 1));   // another type's frame
            Assert.Contains("next frame", vm.Text);
            vm.Show(new RunReport("HenonHeilesBasins", 4, 3, 0, 0, 1) { Trust = new FrameTrust(12, Undecided: 5, StepCap: 5) });
            Assert.Contains("ran out of steps", vm.Warnings);
        }
        finally { (RunDiagnostics.Current, RunDiagnostics.Check) = before; }
    }

    [Fact]
    public void Turning_The_File_Off_Is_Kept_And_Is_In_The_Command()
    {
        var p = new FractalParameters();
        var before = RunReportPrefsStore.Load();
        try
        {
            RunReportPrefsStore.Save(new RunReportPrefs());
            var vm = new ReliabilityViewModel(() => FractalType.HenonHeilesBasins, () => p);
            Assert.True(vm.SaveBeside);
            vm.SaveBeside = false;
            Assert.False(RunReportPrefsStore.Load().SaveBesidePictures);
            Assert.False(new ReliabilityViewModel(() => FractalType.HenonHeilesBasins, () => p).SaveBeside);
        }
        finally { RunReportPrefsStore.Save(before); }
    }
}
