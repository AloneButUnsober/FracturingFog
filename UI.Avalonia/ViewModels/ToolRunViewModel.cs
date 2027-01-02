// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/ToolRunViewModel.cs
// #1210 — the Command panel's "Benchmarks and tests" box: pick a run, choose where its
// report goes, then copy the command or run it here in a child process.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Reactive.Subjects;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

using ReactiveUI;

using FracturingFog.Cli;
using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>One entry of the run list: what it does and roughly how long it takes.</summary>
public sealed record ToolRunOption(ToolRunKind Kind, string Label, string About)
{
    public override string ToString() => Label;
}

public sealed class ToolRunViewModel : ViewModelBase
{
    private readonly Action<string>? _copy;
    private readonly Func<CommandShell> _shell;
    private readonly ConsoleLog _log = new();
    private readonly BehaviorSubject<bool> _canRun = new(false), _canCancel = new(false), _canCopy = new(false);
    private CancellationTokenSource? _cancel;

    public ToolRunViewModel(Action<string>? copy = null, Func<CommandShell>? shell = null)
    {
        _copy = copy;
        _shell = shell ?? (() => ShellQuoting.Default);
        _selected = Options[1];
        CopyCommand = ReactiveCommand.Create(() => _copy?.Invoke(CommandText), _canCopy);
        RunCommand = ReactiveCommand.CreateFromTask(RunAsync, _canRun);
        CancelCommand = ReactiveCommand.Create(() => _cancel?.Cancel(), _canCancel);
        BrowseCommand = ReactiveCommand.CreateFromTask(async () =>
        {
            if (FolderRequested is { } pick && await pick() is { Length: > 0 } dir) Folder = dir;
        });
        Refresh();
    }

    public IReadOnlyList<ToolRunOption> Options { get; } =
    [
        new(ToolRunKind.FullBenchmark, "Benchmark: full", "Times the Mandelbrot engine over 32 combinations of size, depth and theme. Takes minutes. Close other heavy programs, and leave this one idle."),
        new(ToolRunKind.QuickBenchmark, "Benchmark: quick", "Times the built-in test fractal at four zooms. Takes seconds."),
        new(ToolRunKind.EquationBenchmark, "Benchmark: my equation", "Times your own equation at five zooms. Takes seconds."),
        new(ToolRunKind.FastTests, "Tests: fast set", "The tests that take under 5 seconds each. Builds the tests first. Takes minutes."),
        new(ToolRunKind.SlowTests, "Tests: slow set", "The long render-correctness tests. Builds the tests first. Can take most of an hour."),
        new(ToolRunKind.AllTests, "Tests: everything", "The full suite, as needed before a pull request. Builds the tests first. Can take an hour or more."),
        new(ToolRunKind.PictureCheck, "Tests: picture check", "Draws a fixed set of pictures and compares each with its recorded fingerprint. The fingerprints belong to the machine that recorded them."),
    ];

    private ToolRunOption _selected;
    public ToolRunOption Selected
    {
        get => _selected;
        set { if (value == null) return; this.RaiseAndSetIfChanged(ref _selected, value); Refresh(); }
    }

    public string About => _selected.About;
    public bool ShowsFilter => ToolRuns.TakesFilter(_selected.Kind);
    public bool ShowsEquation => _selected.Kind == ToolRunKind.EquationBenchmark;
    public bool ShowsKeepFiles => ToolRuns.IsTestSuite(_selected.Kind);
    public string FilterHint => _selected.Kind == ToolRunKind.FullBenchmark ? ToolRuns.DefaultBenchFilter : "part of a test's name (all when empty)";

    private string? _folder;   // null: the one of Control Center > System > File locations (#71)
    public string Folder { get => _folder ?? global::FracturingFog.Abstractions.FileLocations.Current.Folder(global::FracturingFog.Abstractions.FileKind.Reports); set { this.RaiseAndSetIfChanged(ref _folder, value ?? ""); Refresh(); } }

    private string _filter = "";
    public string Filter { get => _filter; set { this.RaiseAndSetIfChanged(ref _filter, value ?? ""); Refresh(); } }

    private string _equation = "z^2 + c";
    public string Equation { get => _equation; set { this.RaiseAndSetIfChanged(ref _equation, value ?? ""); Refresh(); } }

    private bool _keepFiles;
    public bool KeepFiles { get => _keepFiles; set { this.RaiseAndSetIfChanged(ref _keepFiles, value); Refresh(); } }

    /// <summary>Host folder picker.</summary>
    public Func<Task<string?>>? FolderRequested { get; set; }
    public Func<string?> ProgramPath { get; set; } = () => Environment.ProcessPath;
    public Func<string?> SourcePath { get; set; } = () => ToolRuns.FindSource(AppContext.BaseDirectory);

    public ReactiveCommand<Unit, Unit> CopyCommand { get; }
    public ReactiveCommand<Unit, Unit> RunCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseCommand { get; }

    public ToolRunPlan Plan { get; private set; } = new("", [], []);
    public string CommandText { get; private set; } = "";
    public string Note { get; private set; } = "";
    public bool HasNote => Note.Length > 0;

    private string _status = "";
    public string Status { get => _status; private set { this.RaiseAndSetIfChanged(ref _status, value); this.RaisePropertyChanged(nameof(HasStatus)); } }
    public bool HasStatus => _status.Length > 0;
    private string _logText = "";
    public string Log { get => _logText; private set { this.RaiseAndSetIfChanged(ref _logText, value); this.RaisePropertyChanged(nameof(HasLog)); } }
    public bool HasLog => _logText.Length > 0;

    private bool _isRunning;
    public bool IsRunning { get => _isRunning; private set { this.RaiseAndSetIfChanged(ref _isRunning, value); Publish(); } }

    private static readonly bool s_debugBuild =
        Assembly.GetEntryAssembly()?.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;

    /// <summary>Rebuild the command; also called when the panel's shell changes.</summary>
    public void Refresh()
    {
        Plan = ToolRuns.Build(_selected.Kind, ProgramPath() ?? "FracturingFog.exe", SourcePath(), Folder, _filter, _equation, _keepFiles && ShowsKeepFiles);
        CommandText = Plan.Error.Length > 0 ? "" : Plan.CommandLine(_shell());
        Note = Plan.Error.Length > 0 ? Plan.Error
            : s_debugBuild && !ToolRuns.NeedsSource(_selected.Kind) ? "This is a debug build, so its times are several times too slow. Use a release build to measure." : "";
        foreach (var n in new[] { nameof(About), nameof(ShowsFilter), nameof(ShowsEquation), nameof(ShowsKeepFiles), nameof(FilterHint), nameof(CommandText), nameof(Note), nameof(HasNote) })
            this.RaisePropertyChanged(n);
        Publish();
    }

    private void Publish()
    {
        _canCopy.OnNext(Plan.Error.Length == 0);
        _canRun.OnNext(Plan.Error.Length == 0 && !_isRunning);
        _canCancel.OnNext(_isRunning);
    }

    private async Task RunAsync()
    {
        var plan = Plan;
        string folder = Folder.Trim();
        var context = SynchronizationContext.Current;
        void OnUi(Action a) { if (context != null) context.Post(_ => a(), null); else a(); }

        _log.Clear();
        _log.Add("> " + CommandText, false);
        Log = _log.ToString();
        Status = "Running…";
        IsRunning = true;
        _cancel = new CancellationTokenSource();
        var tests = plan.Executable == "dotnet" && ToolRuns.IsTestSuite(_selected.Kind) ? new TestRunProgress() : null;
        void Show(string text, bool live)
        {
            if (tests != null && tests.Take(text, DateTime.Now, out string progress, out bool keep))
            {
                Status = progress;
                if (!keep) return;
            }
            _log.Add(text, live);
            Log = _log.ToString();
        }
        try
        {
            // Tests run without this session's rendering switches; a benchmark measures with them.
            int? exit = await BatchProcessRunner.RunAsync(plan.Executable, plan.Args, plan.Executable == "dotnet" ? plan.Environment : null,
                (text, live) => OnUi(() => Show(text, live)), _cancel.Token);
            string where = folder.Length > 0 ? " Reports: " + folder : "";
            OnUi(() => Status = exit switch
            {
                null => "Cancelled.",
                0 => "Finished." + where,
                _ => $"Finished with failures (exit code {exit}).{where}",
            });
        }
        catch (Exception ex) { OnUi(() => Status = "Could not run: " + ex.Message); }
        finally
        {
            OnUi(() => IsRunning = false);
            _cancel.Dispose();
            _cancel = null;
        }
    }
}
