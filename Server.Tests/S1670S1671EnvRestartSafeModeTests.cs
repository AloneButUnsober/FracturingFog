// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1670 (epic #1667, S3) — Restart with view hand-off: the relaunch command, the --restore-view
// flag, the hand-off file round trip, and the Environment panel's Restart (saves first; a
// cancelled restart leaves FF open).
// #1671 (S4) — safe mode: the launch plan (risky switches skipped after a crash or GPU reset,
// Shift skips everything) and the marker files' lifecycle across simulated launches.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1670EnvRestartTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ff-s1670-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [Fact]
    public void Relaunch_Apphost_Keeps_Arguments_And_Adds_The_Handoff()
    {
        var (file, args) = EnvRestart.RelaunchCommand(@"C:\FF\FracturingFog.exe",
            [@"C:\FF\FracturingFog.exe", "--renderer", "vulkan"], @"C:\h\view.json");
        Assert.Equal(@"C:\FF\FracturingFog.exe", file);
        Assert.Equal(["--renderer", "vulkan", EnvRestart.RestoreViewFlag, @"C:\h\view.json"], args);
    }

    [Fact]
    public void Relaunch_Under_Dotnet_Passes_The_Assembly_And_Drops_A_Used_Handoff()
    {
        var (file, args) = EnvRestart.RelaunchCommand(@"C:\Program Files\dotnet\dotnet.exe",
            [@"C:\FF\FracturingFog.dll", "--restore-view", @"C:\h\old.json", "--renderer", "dx12"], @"C:\h\new.json");
        Assert.Equal(@"C:\Program Files\dotnet\dotnet.exe", file);
        Assert.Equal([@"C:\FF\FracturingFog.dll", "--renderer", "dx12", "--restore-view", @"C:\h\new.json"], args);
        Assert.Equal(@"C:\h\new.json", EnvRestart.RestorePathFrom(args));
        Assert.Null(EnvRestart.RestorePathFrom(["--renderer", "dx12"]));
        Assert.Null(EnvRestart.RestorePathFrom(["--restore-view"]));   // no value
    }

    [Fact]
    public void Relaunch_Does_Not_Pass_On_Values_Applied_From_The_Saved_File()
    {
        // Smoke test 2026-12-21: FF_PREFER_D3D12 turned off stayed on through restarts,
        // because the child inherited the value and read it as set outside FF.
        var states = EnvironmentSettings.Apply(
            [new("FF_PREFER_D3D12", "1"), new("FF_GPU_LA", "1")],
            n => n == "FF_GPU_LA" ? "0" : null,   // FF_GPU_LA set in the shell: kept
            (_, _) => { });
        Assert.Equal(EnvVarSource.Saved, states["FF_PREFER_D3D12"].Source);   // precondition
        Assert.Equal(EnvVarSource.Shell, states["FF_GPU_LA"].Source);
        Assert.Equal(["FF_PREFER_D3D12"], EnvRestart.NamesAppliedFromSaved(states));
    }

    [Fact]
    public void Restart_Closes_The_Main_Window_In_Shutdown_Mode()
    {
        // Smoke test 2026-12-21: Restart only hid the Control Center, whose Closing handler
        // cancels (hides) unless the main window is shutting down, which vetoed the close.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        string boot = File.ReadAllText(Path.Combine(dir!.FullName, "Hosting", "AvaloniaShellBootstrap.cs"));
        int at = boot.IndexOf("private static async Task<bool> RequestRestartAsync()", StringComparison.Ordinal);
        Assert.True(at > 0);
        string body = boot.Substring(at, boot.IndexOf("return true;", at, StringComparison.Ordinal) - at);
        Assert.Contains("CloseForShutdown()", body);
        Assert.Contains("desktop.Shutdown()", body);
        Assert.Contains("NamesAppliedFromSaved(", body);
        string mw = File.ReadAllText(Path.Combine(dir.FullName, "UI.Avalonia", "Views", "MainWindow.axaml.cs"));
        int cfs = mw.IndexOf("public void CloseForShutdown()", StringComparison.Ordinal);
        Assert.True(cfs > 0);
        Assert.True(mw.IndexOf("_shuttingDown = true;", cfs, StringComparison.Ordinal)
                    < mw.IndexOf("Close();", cfs, StringComparison.Ordinal));
    }

    [Fact]
    public void Handoff_File_Round_Trips_The_View_And_Is_Used_Once()
    {
        var region = new FractalRegion
        {
            Name = "(restart hand-off)",
            FractalType = FractalType.Julia,
            CenterX = -0.743643887037151, CenterXLo = 1.2e-17,
            CenterY = 0.131825904205330,
            Zoom = 4.5e9,
            Iterations = 2400,
        };
        string path = Path.Combine(_dir, "handoff", "view.json");
        ViewHandoff.Write(region, path);
        Assert.True(File.Exists(path));

        var back = ViewHandoff.TakeFrom(path);
        Assert.NotNull(back);
        Assert.Equal(region.FractalType, back!.FractalType);
        Assert.Equal(region.CenterX, back.CenterX);
        Assert.Equal(region.CenterXLo, back.CenterXLo);
        Assert.Equal(region.CenterY, back.CenterY);
        Assert.Equal(region.Zoom, back.Zoom);
        Assert.Equal(region.Iterations, back.Iterations);
        Assert.Equal(region.QualityPresetName, back.QualityPresetName);
        Assert.False(File.Exists(path), "the hand-off is deleted once read");
        Assert.Null(ViewHandoff.TakeFrom(path));
    }

    [Fact]
    public void Handoff_Unreadable_File_Is_Dropped()
    {
        string path = Path.Combine(_dir, "bad.json");
        Directory.CreateDirectory(_dir);
        File.WriteAllText(path, "{ not json");
        Assert.Null(ViewHandoff.TakeFrom(path));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task Panel_Restart_Saves_First_And_A_Cancelled_Restart_Keeps_FF_Open()
    {
        LibraryTestHost.EnsureRx();
        string settings = Path.Combine(_dir, EnvironmentSettings.FileName);
        int calls = 0;
        bool answer = false;
        List<EnvSetting>? savedAtRestart = null;
        var vm = new EnvironmentPanelViewModel(settings, launchSaved: [], current: _ => new(null, EnvVarSource.Default),
            restart: () => { calls++; savedAtRestart = EnvironmentSettings.Load(settings); return Task.FromResult(answer); },
            launchPlan: null, clearSafeMode: () => { });
        Assert.True(vm.CanRestart);
        vm.AllRows.First(r => r.Name == "FF_GPU_LA").ToggleState = true;
        Assert.True(vm.HasUnsavedChanges);

        await vm.RestartAsync();   // the restart is cancelled (the shell answers false)
        Assert.Equal(1, calls);
        Assert.Equal([new EnvSetting("FF_GPU_LA", "1")], savedAtRestart);   // saved before relaunching
        Assert.False(vm.HasUnsavedChanges);
        Assert.Contains("cancelled", vm.Status);

        var bad = vm.AllRows.First(r => r.Entry.Kind == EnvVarKind.Number && r.Entry.Min is not null);
        bad.TextValue = "-1e9";                                          // below its minimum: not saved
        await vm.RestartAsync();
        Assert.Equal(1, calls);                                          // no restart with an unsaved error
        Assert.Contains("Not saved", vm.Status);
    }

    // #2504 — one bar for all changes, the Changed filter, and what needs a restart.
    [Fact]
    public void Panel_Counts_Changes_And_Which_Of_Them_Need_A_Restart()
    {
        LibraryTestHost.EnsureRx();
        string settings = Path.Combine(_dir, EnvironmentSettings.FileName);
        var vm = new EnvironmentPanelViewModel(settings, launchSaved: [],
            current: n => n == "FF_LA" ? new("1", EnvVarSource.Shell) : new(null, EnvVarSource.Default),
            restart: () => Task.FromResult(false), launchPlan: null, clearSafeMode: () => { });
        EnvVarRowViewModel Row(string n) => vm.AllRows.First(r => r.Name == n);
        Assert.False(vm.HasBar);
        Assert.Equal("Changed (1)", vm.ChangedLabel);   // the one set outside FF

        Row("FF_GPU_LA").ToggleIndex = 2;
        Row("FF_HELP_SITE").TextValue = "docs";         // read while FF runs
        Assert.True(Row("FF_GPU_LA").ToggleState);
        Assert.Contains("2 changes not saved · 1 needs a restart", vm.PendingText);
        vm.OnlyChanged = true;
        Assert.Equal(["FF_GPU_LA", "FF_HELP_SITE", "FF_LA"], vm.Rows.Select(r => r.Name).Order(StringComparer.Ordinal));
        Row("FF_GPU_LA").ToggleIndex = 0;
        Assert.Null(Row("FF_GPU_LA").PendingValue);     // unset again
        Assert.Contains(Row("FF_GPU_LA"), vm.Rows);     // a row does not vanish under the pointer
        Assert.Contains("1 change not saved · no restart needed", vm.PendingText);

        vm.Save();
        Assert.False(vm.HasBar);                        // nothing to save, nothing waits for a restart
        Assert.Equal("live", Row("FF_HELP_SITE").RestartMark);
        Row("FF_GPU_LA").ToggleIndex = 1;
        vm.Save();
        Assert.True(vm.OnlyRestartLeft);
        Row("FF_GPU_LA").ToggleIndex = 2;
        Assert.False(vm.OnlyRestartLeft);
        vm.Revert();
        Assert.Equal(1, Row("FF_GPU_LA").ToggleIndex);
        Assert.False(vm.HasUnsavedChanges);
    }

    // #2504 — "live" is only true when a save reaches this process.
    [Fact]
    public void A_Saved_Live_Switch_Reaches_This_Process_Unless_Set_Outside()
    {
        var set = new List<(string, string?)>();
        var none = new Dictionary<string, EnvVarState>();
        EnvSetting[] saved = [new("FF_HELP_SITE", "docs"), new("FF_GPU_LA", "1")];
        var now = EnvironmentSettings.ApplyLive(saved, none, (n, v) => set.Add((n, v)));
        Assert.Equal([("FF_HELP_SITE", "docs")], set);   // the other waits for the next start
        Assert.Equal(["FF_HELP_SITE"], EnvRestart.NamesAppliedFromSaved(now));   // so a restart does not inherit it
        set.Clear();
        now = EnvironmentSettings.ApplyLive([], now, (n, v) => set.Add((n, v)));
        Assert.Equal([("FF_HELP_SITE", null)], set);
        Assert.Equal(EnvVarSource.Default, now["FF_HELP_SITE"].Source);
        set.Clear();
        EnvironmentSettings.ApplyLive(saved, new Dictionary<string, EnvVarState> { ["FF_HELP_SITE"] = new("x", EnvVarSource.Shell) }, (n, v) => set.Add((n, v)));
        Assert.Empty(set);
    }

    [Fact]
    public void Panel_Without_A_Shell_Offers_No_Restart()
    {
        LibraryTestHost.EnsureRx();
        var vm = new EnvironmentPanelViewModel(Path.Combine(_dir, EnvironmentSettings.FileName), launchSaved: [],
            current: _ => new(null, EnvVarSource.Default), launchPlan: null, clearSafeMode: () => { });
        Assert.False(vm.CanRestart);
        Assert.Contains("Close and reopen", vm.RestartText);
    }

    [Fact]
    public void Program_Reads_The_Handoff_Flag_Before_The_Shell_Starts()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "FracturingFogCLD.sln"))) dir = dir.Parent;
        string src = File.ReadAllText(Path.Combine(dir!.FullName, "Program.cs"));
        int read = src.IndexOf("EnvRestart.PendingRestorePath = ", StringComparison.Ordinal);
        Assert.True(read > 0, "Program.Main must hand the --restore-view path to the shell");
        Assert.True(src.IndexOf("AvaloniaShell.Run(", read, StringComparison.Ordinal) > read);
    }
}

public sealed class S1671EnvSafeModeTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ff-s1671-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        EnvSafeMode.FirstFrameDone();   // never leave this process's marker path behind
        try { Directory.Delete(_dir, true); } catch { }
    }

    private const string Risky = "FF_PREFER_D3D12";
    private const string Safe = "FF_GPU_LA";
    private static readonly DateTime Now = new(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
    private static readonly List<EnvSetting> Saved = [new(Risky, "1"), new(Safe, "1")];

    [Fact]
    public void Catalog_Marks_The_Driver_Risks_Danger()
    {
        // Preconditions: one risky and one ordinary switch, as the plan tests use them.
        Assert.True(EnvSafeMode.IsRisky(Risky));
        Assert.False(EnvSafeMode.IsRisky(Safe));
        foreach (var n in new[] { "FF_SHALLOW_BAND_MS", "FF_SHALLOW_BANDROWS", "FF_GPU_PERTURB_BUDGET_MS" })
            Assert.True(EnvSafeMode.IsRisky(n), n);
        Assert.All(EnvVarCatalog.All.Where(e => e.Risk == EnvVarRisk.Danger), e => Assert.False(string.IsNullOrEmpty(e.Warning)));
    }

    [Fact]
    public void Plan_Normal_Launch_Applies_Everything_And_Guards_The_Risky_Ones()
    {
        var p = EnvSafeMode.Plan(Saved, shiftHeld: false, markerLeft: false, gpuReset: null, persisted: null, Now);
        Assert.Equal(Saved, p.ToApply);
        Assert.Empty(p.Skipped);
        Assert.Null(p.Safe);
        Assert.Equal([Risky], p.RiskyApplied);
        Assert.Null(p.Notice);
    }

    [Theory]
    [InlineData(true, null, "did not reach its first frame")]
    [InlineData(false, "GPU reset: restoring the display...", "GPU reset during the last session")]
    public void Plan_After_A_Crash_Or_GPU_Reset_Skips_Only_The_Risky_Switches(bool markerLeft, string? gpuReset, string why)
    {
        var p = EnvSafeMode.Plan(Saved, false, markerLeft, gpuReset, null, Now);
        Assert.Equal([new EnvSetting(Safe, "1")], p.ToApply);
        Assert.Equal([Risky], p.Skipped);
        Assert.NotNull(p.Safe);
        Assert.Contains(why, p.Safe!.Reason);
        Assert.Empty(p.RiskyApplied);
        Assert.Contains(Risky, p.Notice);
        Assert.Contains("Safe mode", p.Notice);
    }

    [Fact]
    public void Plan_Evidence_Without_Risky_Switches_Is_No_Safe_Mode()
    {
        var p = EnvSafeMode.Plan([new(Safe, "1")], false, markerLeft: true, gpuReset: "reset", persisted: null, Now);
        Assert.Null(p.Safe);
        Assert.Single(p.ToApply);
    }

    [Fact]
    public void Plan_While_Safe_Mode_Holds_Every_Risky_Switch_Waits()
    {
        var persisted = new EnvSafeModeState([Risky], EnvSafeMode.MarkerReason, Now);
        var saved = new List<EnvSetting>(Saved) { new("FF_SHALLOW_BAND_MS", "1500") };   // saved since
        var p = EnvSafeMode.Plan(saved, false, false, null, persisted, Now);
        Assert.Equal(["FF_PREFER_D3D12", "FF_SHALLOW_BAND_MS"], p.Skipped);
        Assert.Equal([new EnvSetting(Safe, "1")], p.ToApply);
    }

    [Fact]
    public void Plan_Shift_Skips_Every_Saved_Switch()
    {
        var p = EnvSafeMode.Plan(Saved, shiftHeld: true, markerLeft: true, gpuReset: null, persisted: null, Now);
        Assert.Empty(p.ToApply);
        Assert.Equal([Risky, Safe], p.Skipped);
        Assert.True(p.ShiftSkipped);
        Assert.Contains("Shift", p.Notice);
    }

    [Fact]
    public void Marker_Lifecycle_Across_Launches()
    {
        string marker = Path.Combine(_dir, EnvSafeMode.MarkerFileName);
        string safeFile = Path.Combine(_dir, EnvSafeMode.SafeFileName);

        // 1. A risky launch writes the marker; its first frame clears it.
        var p1 = EnvSafeMode.Decide(Saved, false, _dir);
        Assert.Equal([Risky], p1.RiskyApplied);
        Assert.True(File.Exists(marker));
        EnvSafeMode.FirstFrameDone();
        Assert.False(File.Exists(marker));

        // 2. A risky launch that never reaches its first frame (simulated crash) ...
        EnvSafeMode.Decide(Saved, false, _dir);
        Assert.True(File.Exists(marker));
        // 3. ... makes the next launch a safe-mode one: risky skipped, saved as safe mode, no marker.
        var p3 = EnvSafeMode.Decide(Saved, false, _dir);
        Assert.Equal([Risky], p3.Skipped);
        Assert.Contains("first frame", p3.Notice);
        Assert.False(File.Exists(marker));
        Assert.True(File.Exists(safeFile));

        // 4. Safe mode holds on the next launches until it is cleared.
        Assert.Equal([Risky], EnvSafeMode.Decide(Saved, false, _dir).Skipped);
        // Shift neither clears nor consumes anything.
        var shift = EnvSafeMode.Decide(Saved, true, _dir);
        Assert.True(shift.ShiftSkipped);
        Assert.True(File.Exists(safeFile));

        // 5. "Turn them back on": the risky switch applies again, guarded by a new marker.
        EnvSafeMode.Clear(_dir);
        var p5 = EnvSafeMode.Decide(Saved, false, _dir);
        Assert.Equal([Risky], p5.RiskyApplied);
        Assert.True(File.Exists(marker));
        EnvSafeMode.FirstFrameDone();

        // 6. A GPU reset in a session also leads to safe mode, once.
        EnvSafeMode.RecordGpuReset("GPU reset: restoring the display...", _dir);
        var p6 = EnvSafeMode.Decide(Saved, false, _dir);
        Assert.Equal([Risky], p6.Skipped);
        Assert.Contains("GPU reset", p6.Safe!.Reason);
        Assert.False(File.Exists(Path.Combine(_dir, EnvSafeMode.GpuResetFileName)));
    }

    [Fact]
    public async Task Panel_Shows_Why_And_Turns_The_Switches_Back_On()
    {
        LibraryTestHost.EnsureRx();
        var plan = EnvSafeMode.Plan(Saved, false, markerLeft: true, gpuReset: null, persisted: null, Now);
        int cleared = 0, restarts = 0;
        var vm = new EnvironmentPanelViewModel(Path.Combine(_dir, EnvironmentSettings.FileName), launchSaved: [],
            current: _ => new(null, EnvVarSource.Default),
            restart: () => { restarts++; return Task.FromResult(true); },
            launchPlan: plan, clearSafeMode: () => cleared++);
        Assert.True(vm.IsSafeMode);
        Assert.Contains(Risky, vm.SafeModeText);

        await vm.ReenableRiskyAsync();
        Assert.Equal(1, cleared);
        Assert.Equal(1, restarts);
        Assert.False(vm.IsSafeMode);
        Assert.Null(vm.SafeModeText);

        var shiftVm = new EnvironmentPanelViewModel(Path.Combine(_dir, "s.json"), launchSaved: [],
            current: _ => new(null, EnvVarSource.Default), launchPlan: EnvSafeMode.Plan(Saved, true, false, null, null, Now),
            clearSafeMode: () => { });
        Assert.False(shiftVm.IsSafeMode);          // nothing to turn back on
        Assert.Contains("Shift", shiftVm.SafeModeText);
    }
}
