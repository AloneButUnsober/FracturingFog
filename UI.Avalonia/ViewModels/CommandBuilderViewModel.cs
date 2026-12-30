// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/CommandBuilderViewModel.cs
// #994 (CB2 of #64) — the Control Center "Command" section: a configuration
// front-end on the --batch CLI. Rows are generated from BatchFlagCatalog and
// bound to a CommandComposer; every edit rebuilds the command and runs it
// through the real parser, so the panel can never offer a command the CLI
// would reject without saying so.
//
// #2086 (UI redesign board 31): flag search across name / aliases / help /
// choices, an All | Set only filter, one flat list of group headers and rows
// (typing a value includes a flag, ⟲ removes it), the command as clickable
// tokens that jump to their rows, "Parse pasted" (CommandLineSplitter →
// CommandComposer.Load), a Checks list with one-click fixes for requires,
// and the run's own progress line read into a bar, frame count and ETA.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Reactive.Linq;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Media;

using ReactiveUI;

using FracturingFog.Batch;
using FracturingFog.Cli;
using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Services;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>Result of reading the live view as batch arguments. <paramref name="Output"/>
/// (#2081) is the active Output profile, whose encode choice seeds <c>--encode</c> /
/// <c>--lossless</c>; null leaves those flags alone. <paramref name="Environment"/> (#1672)
/// is the rendering FF_* switches set in the live session, written as the command's
/// environment prefix.</summary>
public sealed record LiveCommandSeed(IReadOnlyList<string> Args, IReadOnlyList<string> Gaps, OutputProfile? Output = null,
    IReadOnlyList<EnvSetting>? Environment = null);

/// <summary>#2506 — what a remote render needs from the vault: the master password, or why it cannot be had.</summary>
public readonly record struct RemotePassword(string? Password, string? Problem);

public sealed record CommandModeOption(BatchMode Mode, string Label);

public sealed class CommandBuilderViewModel : ViewModelBase
{
    private readonly Func<int, int, LiveCommandSeed?>? _liveSeed;
    private readonly Action<string>? _copy;
    private readonly Func<IReadOnlyList<EnvSetting>> _liveEnvironment;

    public CommandBuilderViewModel(Func<int, int, LiveCommandSeed?>? liveSeed = null, Action<string>? copy = null,
        Func<IReadOnlyList<EnvSetting>>? liveEnvironment = null)
    {
        _liveSeed = liveSeed;
        _copy = copy;
        _liveEnvironment = liveEnvironment ?? (() => EnvPrefix.Live());
        Composer = new CommandComposer();
        Tools = new ToolRunViewModel(copy, () => _shell);   // #1210

        Groups = new ObservableCollection<CommandFlagGroupViewModel>(
            BatchFlagCatalog.All
                .Where(s => !CommandComposer.IsModeFlag(s.Name))
                .GroupBy(s => s.Group)
                .Select(g => new CommandFlagGroupViewModel(g.Key, g.Select(s => new CommandFlagRowViewModel(s, this)), this)));
        var flat = new List<object>();
        foreach (var g in Groups) { flat.Add(g); flat.AddRange(g.Rows); }
        FlagItems = flat;

        SeedFromLiveCommand = ReactiveCommand.Create(SeedFromLive);
        CopyCommand = ReactiveCommand.Create(Copy);
        ResetCommand = ReactiveCommand.Create(() => { _environment = []; Composer.Reset(); GapWarning = ""; Refresh(); });
        BrowseModeValueCommand = ReactiveCommand.CreateFromTask(BrowseModeValueAsync);
        SaveScriptCommand = ReactiveCommand.CreateFromTask(SaveScriptAsync);
        // Plain subjects (not WhenAnyValue) so the VM needs no ReactiveUI bootstrap.
        RunCommand = ReactiveCommand.CreateFromTask(RunAsync, _canRun);
        CancelRunCommand = ReactiveCommand.Create(() => _runCancel?.Cancel(), _canCancel);
        JumpToFlagCommand = ReactiveCommand.Create<string>(f => JumpTo(f));
        JumpToGroupCommand = ReactiveCommand.Create<CommandFlagGroupViewModel>(JumpToGroup);
        ParsePastedCommand = ReactiveCommand.Create(ParseOrEdit);
        CancelEditCommand = ReactiveCommand.Create(() => { IsEditingCommand = false; ParseMessage = ""; });
        CheckActionCommand = ReactiveCommand.Create<CommandCheckItem>(c => c?.Action?.Invoke());
        ShowAllCommand = ReactiveCommand.Create(() => { SetOnly = false; });
        ShowSetOnlyCommand = ReactiveCommand.Create(() => { SetOnly = true; });

        Composer.Changed += Refresh;
        Refresh();
    }

    public CommandComposer Composer { get; }
    /// <summary>#1210 — benchmarks and test suites.</summary>
    public ToolRunViewModel Tools { get; }
    public ObservableCollection<CommandFlagGroupViewModel> Groups { get; }

    public ReactiveCommand<Unit, Unit> SeedFromLiveCommand { get; }
    public ReactiveCommand<Unit, Unit> CopyCommand { get; }
    public ReactiveCommand<Unit, Unit> ResetCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseModeValueCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveScriptCommand { get; }
    public ReactiveCommand<Unit, Unit> RunCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelRunCommand { get; }
    public ReactiveCommand<string, Unit> JumpToFlagCommand { get; }
    public ReactiveCommand<Unit, Unit> ParsePastedCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelEditCommand { get; }
    public ReactiveCommand<CommandCheckItem, Unit> CheckActionCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowAllCommand { get; }
    public ReactiveCommand<Unit, Unit> ShowSetOnlyCommand { get; }

    /// <summary>#2086 — group headers and their rows in one list (catalog order).</summary>
    public IReadOnlyList<object> FlagItems { get; }

    public IEnumerable<CommandFlagRowViewModel> AllRows => Groups.SelectMany(g => g.Rows);

    public CommandFlagRowViewModel? RowFor(string flag)
    {
        var spec = BatchFlagCatalog.Find(flag);
        return spec == null ? null : AllRows.FirstOrDefault(r => r.Spec.Name == spec.Name);
    }

    // ── Search + Set only (#2086) ────────────────────────────────────────────

    private string _flagSearch = "";
    /// <summary>Filters the rows by name, aliases, help and choices.</summary>
    public string FlagSearch
    {
        get => _flagSearch;
        set { this.RaiseAndSetIfChanged(ref _flagSearch, value ?? ""); ApplyFilter(); }
    }

    private bool _setOnly;
    private HashSet<string> _setOnlyKeep = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Show only the flags in the command. Rows set when the filter went
    /// on stay listed until it is toggled again, so a row never vanishes while
    /// its value is being retyped.</summary>
    public bool SetOnly
    {
        get => _setOnly;
        set
        {
            if (_setOnly == value) return;
            _setOnlyKeep = new HashSet<string>(AllRows.Where(r => r.IsSelected).Select(r => r.Name), StringComparer.OrdinalIgnoreCase);
            this.RaiseAndSetIfChanged(ref _setOnly, value);
            this.RaisePropertyChanged(nameof(ShowAll));
            ApplyFilter();
        }
    }
    public bool ShowAll { get => !_setOnly; set => SetOnly = !value; }

    /// <summary>A search or Set only is narrowing the list.</summary>
    public bool IsFiltering => _setOnly || _flagSearch.Trim().Length > 0;

    public int SetFlagCount => AllRows.Count(r => r.IsSelected && r.IsVisible);
    public string SetOnlyLabel => $"Set only ({SetFlagCount})";
    public string GroupsHeader => "for " + Modes.First(m => m.Mode == Composer.Mode).Label + (Composer.Remote ? " (remote)" : "");

    internal bool Matches(CommandFlagRowViewModel row)
    {
        if (_setOnly && !row.IsSelected && !_setOnlyKeep.Contains(row.Name)) return false;
        string q = _flagSearch.Trim();
        if (q.Length == 0) return true;
        var s = row.Spec;
        bool Has(string? t) => t != null && t.Contains(q, StringComparison.OrdinalIgnoreCase);
        return Has(s.Name) || s.Aliases.Any(Has) || Has(s.Help) || s.Choices.Any(Has) || Has(s.ValueHint);
    }

    private void ApplyFilter()
    {
        foreach (var g in Groups) g.RefreshFilter();
        this.RaisePropertyChanged(nameof(IsFiltering));
        this.RaisePropertyChanged(nameof(HasNoMatches));
    }

    public bool HasNoMatches => IsFiltering && !AllRows.Any(r => r.IsShownWide);

    /// <summary>The groups column: a group jumps the list to it.</summary>
    public ReactiveCommand<CommandFlagGroupViewModel, Unit> JumpToGroupCommand { get; }

    /// <summary>Raised with a group or row the view should scroll into view.</summary>
    public event EventHandler<object>? JumpRequested;

    internal void JumpToGroup(CommandFlagGroupViewModel group)
    {
        if (!group.HasShownRows && IsFiltering) { FlagSearch = ""; SetOnly = false; }
        group.IsExpanded = true;
        JumpRequested?.Invoke(this, group);
    }

    private CommandFlagRowViewModel? _currentRow;
    /// <summary>The row last jumped to (its command token is marked).</summary>
    public string CurrentFlag => _currentRow?.Name ?? "";

    private string _jumpNote = "";
    public string JumpNote { get => _jumpNote; private set { this.RaiseAndSetIfChanged(ref _jumpNote, value); this.RaisePropertyChanged(nameof(HasJumpNote)); } }
    public bool HasJumpNote => _jumpNote.Length > 0;

    /// <summary>Show <paramref name="flag"/>'s row: clear a filter hiding it, open
    /// its group, mark it and ask the view to scroll to it. False when the flag
    /// has no row here (a mode flag) or does not apply in this mode.</summary>
    public bool JumpTo(string flag)
    {
        var row = RowFor(flag);
        if (row == null) { JumpNote = CommandComposer.IsModeFlag(flag) ? $"{flag} is set by the Mode above." : ""; return false; }
        if (!row.IsVisible) { JumpNote = $"{row.Name} does not apply in this mode."; return false; }
        JumpNote = "";
        if (!row.IsShownWide) { _flagSearch = ""; this.RaisePropertyChanged(nameof(FlagSearch)); _setOnly = false; this.RaisePropertyChanged(nameof(SetOnly)); this.RaisePropertyChanged(nameof(ShowAll)); ApplyFilter(); }
        row.Group.IsExpanded = true;
        if (_currentRow != null) _currentRow.IsCurrent = false;
        _currentRow = row;
        row.IsCurrent = true;
        this.RaisePropertyChanged(nameof(CurrentFlag));
        foreach (var t in CommandTokens) t.IsCurrent = t.Flag == row.Name;
        JumpRequested?.Invoke(this, row);
        return true;
    }

    // ── Command tokens (#2086) ───────────────────────────────────────────────

    /// <summary>The command as clickable tokens (a flag with its value).</summary>
    public ObservableCollection<CommandTokenItem> CommandTokens { get; } = new();

    private void RebuildTokens()
    {
        var list = new List<CommandTokenItem>();
        // #1672 — the environment prefix, one token per switch, before the executable
        // (smoke test: it was in Copy / Save script / Run but never on screen).
        foreach (var s in _environment)
            list.Add(new CommandTokenItem(EnvPrefix.Format([s], _shell).TrimEnd(), "", "", CommandTokenKind.Environment));
        string exe = ExecutableName();
        string qexe = ShellQuoting.Quote(exe, _shell);
        if (_shell == CommandShell.PowerShell && qexe != exe) qexe = "& " + qexe;
        list.Add(new CommandTokenItem(qexe, "", "", CommandTokenKind.Executable));
        list.Add(new CommandTokenItem("--batch", "", "", CommandTokenKind.Mode));
        var args = Composer.Args();
        for (int i = 0; i < args.Count; i++)
        {
            var spec = BatchFlagCatalog.Find(args[i]);
            string flagText = ShellQuoting.Quote(args[i], _shell);
            if (spec == null) { list.Add(new CommandTokenItem(flagText, "", "", CommandTokenKind.Value)); continue; }
            string value = spec.TakesValue && i + 1 < args.Count ? ShellQuoting.Quote(args[++i], _shell) : "";
            var kind = CommandComposer.IsModeFlag(spec.Name) ? CommandTokenKind.Mode : CommandTokenKind.Flag;
            list.Add(new CommandTokenItem(flagText, value, spec.Name, kind) { IsCurrent = spec.Name == CurrentFlag });
        }
        CommandTokens.Clear();
        foreach (var t in list) CommandTokens.Add(t);
    }

    // ── Paste to parse (#2086) ───────────────────────────────────────────────

    private bool _isEditingCommand;
    /// <summary>The command box is an editable text box (paste a command, then Parse).</summary>
    public bool IsEditingCommand
    {
        get => _isEditingCommand;
        set
        {
            this.RaiseAndSetIfChanged(ref _isEditingCommand, value);
            this.RaisePropertyChanged(nameof(ParseButtonLabel));
            if (value) EditText = CommandText;
        }
    }

    private string _editText = "";
    public string EditText { get => _editText; set => this.RaiseAndSetIfChanged(ref _editText, value ?? ""); }

    public string ParseButtonLabel => _isEditingCommand ? "Parse" : "Parse pasted";

    private string _parseMessage = "";
    public string ParseMessage { get => _parseMessage; private set { this.RaiseAndSetIfChanged(ref _parseMessage, value); this.RaisePropertyChanged(nameof(HasParseMessage)); } }
    public bool HasParseMessage => _parseMessage.Length > 0;

    private bool _parseFailed;
    public bool ParseFailed { get => _parseFailed; private set => this.RaiseAndSetIfChanged(ref _parseFailed, value); }

    private void ParseOrEdit()
    {
        if (!_isEditingCommand) { IsEditingCommand = true; ParseMessage = "Paste a command (or a saved script) over this text, then press Parse."; ParseFailed = false; return; }
        if (LoadCommandLine(_editText)) IsEditingCommand = false;
    }

    /// <summary>Load a pasted command line (any of the three shells; the selected
    /// one is tried first) into the rows. False, with <see cref="ParseMessage"/>
    /// saying why, when no shell's reading of it is a batch command.</summary>
    public bool LoadCommandLine(string text)
    {
        string? firstError = null;
        foreach (var shell in new[] { _shell }.Concat(Shells.Where(s => s != _shell)))
        {
            var args = CommandLineSplitter.BatchArgs(text, shell);
            if (args.Count == 0) { firstError ??= "No batch arguments found in the pasted text."; continue; }
            try
            {
                var env = EnvPrefix.Parse(text, shell);   // #1672 — the prefix comes back too
                _environment = env;
                Composer.Load(args);
                var envGaps = EnvPrefix.Gaps(_liveEnvironment(), env);
                GapWarning = envGaps.Count > 0
                    ? "Not represented (rendered output will differ): " + string.Join("; ", envGaps)
                    : "";
                Refresh();
                int n = Composer.Emitted.Count() + Composer.Parked.Count();
                ParseMessage = $"Loaded {n} option{(n == 1 ? "" : "s")} ({shell} quoting).";
                ParseFailed = false;
                return true;
            }
            catch (ArgumentException ex) { firstError ??= ex.Message.Split(" (Parameter")[0]; }
        }
        ParseMessage = "Could not read that command: " + (firstError ?? "nothing to parse.");
        ParseFailed = true;
        return false;
    }

    // ── Checks (#2086) ───────────────────────────────────────────────────────

    /// <summary>Problems with the command, each with a fix or a way to its row.</summary>
    public ObservableCollection<CommandCheckItem> Checks { get; } = new();
    public bool HasChecks => Checks.Count > 0;

    /// <summary>One-click fixes for <paramref name="row"/>'s unmet needs: add a
    /// required flag (its default value) or set the choice it needs.</summary>
    internal IReadOnlyList<(string Label, Action Apply)> FixesFor(CommandFlagRowViewModel row)
    {
        var fixes = new List<(string, Action)>();
        if (!row.IsSelected) return fixes;
        var effective = Composer.Effective();
        foreach (var r in row.Spec.Requires.Where(r => !effective.Contains(r)))
        {
            var need = BatchFlagCatalog.Find(r);
            if (need == null) continue;
            string? v = need.Kind == BatchFlagKind.Switch ? null
                : need.Default ?? (need.Kind == BatchFlagKind.Choice && need.Choices.Length > 0 ? need.Choices[0] : null);
            if (need.Kind == BatchFlagKind.Switch || v != null)
                fixes.Add(($"Add {need.Name}", () => Composer.Set(need.Name, v)));
            else
                fixes.Add(($"Set {need.Name}", () => { Composer.Set(need.Name, ""); JumpTo(need.Name); }));
        }
        if (row.Spec.RequiresChoice is { } rc)
        {
            string? current = Composer.IsSelected(rc.Flag) ? Composer.ValueOf(rc.Flag) : BatchFlagCatalog.Find(rc.Flag)?.Default;
            if (!rc.Values.Contains(current ?? "", StringComparer.OrdinalIgnoreCase) && rc.Values.Length > 0)
                fixes.Add(($"Set {rc.Flag} {rc.Values[0]}", () => Composer.Set(rc.Flag, rc.Values[0])));
        }
        return fixes;
    }

    // Set, but not in the command: what a server cannot do apart from what the mode or the fractal does not use.
    private IEnumerable<string> ParkedNotes()
    {
        if (Composer.UsesRenderPreset)
        {
            if (Composer.Parked.ToList() is { Count: > 0 } unread)
                yield return "The saved render preset is the whole request, so these are kept but not used: " + string.Join(", ", unread.Select(s => s.Name));
            yield break;
        }
        var server = Composer.ParkedByServer.Select(s => s.Name).ToList();
        if (server.Count > 0) yield return "A server cannot do these, so they are kept but not used: " + string.Join(", ", server);
        var other = Composer.Parked.Select(s => s.Name).Except(server).ToList();
        if (other.Count > 0) yield return "Kept but not used in this mode / fractal: " + string.Join(", ", other);
    }

    // ── A render on another computer (#2506) ──────────────────────────────

    /// <summary>The master password a connection of that name needs, or why there is none. Set by the shell.</summary>
    public Func<string, RemotePassword>? RemotePasswordFor { get; set; }

    /// <summary>The user wants the connections (to unlock the vault, or to add one).</summary>
    public event Action? ConnectionsRequested;

    private RemotePassword PasswordNow()
        => Composer.Remote && Composer.ValueOf(BatchFlags.Connection) is { Length: > 0 } name && RemotePasswordFor is { } ask
            ? ask(name) : default;

    /// <summary>The vault was locked or unlocked, or a connection saved.</summary>
    public void ConnectionsChanged()
    {
        _names.Remove((BatchFlagSource.RemoteConnection, null));
        if (Composer.Remote) Refresh();
    }

    /// <summary>Make the command a render on the server of <paramref name="connection"/> (null: the one it has).</summary>
    public void RenderRemotely(string? connection)
    {
        _names.Remove((BatchFlagSource.RemoteConnection, null));
        Composer.Batch(() =>
        {
            Composer.Remote = true;
            if (Composer.Mode is not (BatchMode.Image or BatchMode.Video)) Composer.Mode = BatchMode.Image;
            if (!string.IsNullOrWhiteSpace(connection)) Composer.Set(BatchFlags.Connection, connection);
        });
    }

    /// <summary><see cref="RenderRemotely"/> with the picture on screen.</summary>
    public void RenderLiveViewRemotely(string? connection)
    {
        Composer.Clear(BatchFlags.Render);
        RenderRemotely(connection);
        SeedFromLive();
    }

    /// <summary>Replace the command with a saved render preset, as ordinary options.</summary>
    public void LoadRenderPreset(string name, IReadOnlyList<string> args, IReadOnlyList<string> lost, string? connection)
    {
        _environment = [];
        Composer.Batch(() => { Composer.Load(args); RenderRemotely(connection); });
        GapWarning = lost.Count == 0 ? "" : $"Render preset '{name}': there is no option for " + string.Join("; ", lost);
        Refresh();
    }

    // The rendering switches set this computer's renderer; a server has its own.
    private IReadOnlyList<EnvSetting> EnvironmentNow => Composer.Remote ? [] : _environment;

    private void RebuildChecks()
    {
        var list = new List<CommandCheckItem>();
        if (!IsValid)
        {
            string? flag = System.Text.RegularExpressions.Regex.Matches(ValidationMessage, @"--?[a-z][a-z0-9-]*")
                .Select(m => m.Value).FirstOrDefault(f => RowFor(f) is { IsVisible: true });
            list.Add(new CommandCheckItem(ValidationMessage, true, flag != null ? "Show " + flag : "", flag != null ? () => JumpTo(flag) : null));
        }
        foreach (var row in AllRows.Where(r => r.IsVisible && r.IsSelected && r.StatusIsWarning))
        {
            var fix = FixesFor(row).FirstOrDefault();
            if (fix.Apply != null)
                list.Add(new CommandCheckItem($"{row.Name} {row.Status}.", true, fix.Label, fix.Apply));
            else if (row.IsBlocked)
                list.Add(new CommandCheckItem($"{row.Name} {row.Status}.", true, "Remove " + row.Name, () => Composer.Clear(row.Spec.Name)));
            else
                list.Add(new CommandCheckItem($"{row.Name}: {row.Status}.", true, "Show", () => JumpTo(row.Name)));
        }
        if (PasswordNow().Problem is { Length: > 0 } locked)
            list.Add(new CommandCheckItem(locked, true, "Open Remote", () => ConnectionsRequested?.Invoke()));
        if (Composer.HasPlaceholderOutput)
            list.Add(new CommandCheckItem("Set an output path before running.", true, "Choose…",
                () => { if (RowFor(BatchFlags.Out) is { } o) { JumpTo(o.Name); _ = BrowseAsync(o); } }));
        if (HasModeValue && NotFoundNote(ModeValueSource, ModeValue) is { Length: > 0 } missing)
            list.Add(new CommandCheckItem(char.ToUpperInvariant(missing[0]) + missing[1..] + ": the batch will stop with 'not found'.", true, "", null));
        if (_shell != CommandShell.Bash && ShellQuoting.QuotedParamKeys(Composer.Args()) is { Count: > 0 } quoted)
            list.Add(new CommandCheckItem($"--param {string.Join(", ", quoted)} holds double quotes: Run works, but a copied {_shell} line can't pass it. Use --param {quoted[0]}=@file.txt.", true, "", null));
        foreach (string note in ParkedNotes()) list.Add(new CommandCheckItem(note, false, "", null));
        Checks.Clear();
        foreach (var c in list) Checks.Add(c);
        this.RaisePropertyChanged(nameof(HasChecks));
    }

    // ── Shell dialect, script, run (#999) ────────────────────────────────────

    public IReadOnlyList<CommandShell> Shells { get; } = new[] { CommandShell.PowerShell, CommandShell.Cmd, CommandShell.Bash };

    private CommandShell _shell = ShellQuoting.Default;
    /// <summary>The shell the command text is quoted for.</summary>
    public CommandShell SelectedShell
    {
        get => _shell;
        set { this.RaiseAndSetIfChanged(ref _shell, value); Refresh(); Tools.Refresh(); }
    }

    /// <summary>Host save-file picker for a script (suggested name, shell).</summary>
    public Func<string, CommandShell, Task<string?>>? ScriptPathRequested { get; set; }

    /// <summary>The executable Run launches (the running app by default).</summary>
    public Func<string?> RunExecutable { get; set; } = () => Environment.ProcessPath;

    private string _runStatus = "";
    public string RunStatus { get => _runStatus; private set { this.RaiseAndSetIfChanged(ref _runStatus, value); this.RaisePropertyChanged(nameof(HasRunStatus)); } }
    public bool HasRunStatus => _runStatus.Length > 0;

    private readonly ConsoleLog _log = new();
    private string _runLog = "";
    /// <summary>The run's console output (CR-redrawn progress collapses to one line).</summary>
    public string RunLog { get => _runLog; private set { this.RaiseAndSetIfChanged(ref _runLog, value); this.RaisePropertyChanged(nameof(HasRunLog)); } }
    public bool HasRunLog => _runLog.Length > 0;

    private double _runProgress;
    /// <summary>0..1 from the batch's progress line (#2086).</summary>
    public double RunProgress { get => _runProgress; private set => this.RaiseAndSetIfChanged(ref _runProgress, value); }

    private string _runProgressText = "";
    /// <summary>"Frames · frame 21/50 · 42 % · ETA 00:17".</summary>
    public string RunProgressText { get => _runProgressText; private set { this.RaiseAndSetIfChanged(ref _runProgressText, value); this.RaisePropertyChanged(nameof(HasRunProgress)); } }
    public bool HasRunProgress => _runProgressText.Length > 0;

    private bool _isLogExpanded = true;
    public bool IsLogExpanded { get => _isLogExpanded; set => this.RaiseAndSetIfChanged(ref _isLogExpanded, value); }

    /// <summary>Feed one line of batch output to the progress readout.</summary>
    public void ReadProgress(string text)
    {
        if (!BatchProgressLine.TryParse(text, out var line) || line == null) return;
        RunProgress = line.Fraction;
        RunProgressText = line.Summary;
    }

    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        private set { this.RaiseAndSetIfChanged(ref _isRunning, value); PublishRunState(); }
    }

    /// <summary>Run is offered for a valid command with a real output path.</summary>
    public bool CanRun => !_isRunning && IsValid && !Composer.HasPlaceholderOutput;

    private CancellationTokenSource? _runCancel;
    private readonly System.Reactive.Subjects.BehaviorSubject<bool> _canRun = new(false);
    private readonly System.Reactive.Subjects.BehaviorSubject<bool> _canCancel = new(false);

    private void PublishRunState()
    {
        this.RaisePropertyChanged(nameof(CanRun));
        _canRun.OnNext(CanRun);
        _canCancel.OnNext(_isRunning);
    }

    private async Task SaveScriptAsync()
    {
        if (ScriptPathRequested is not { } pick) return;
        var path = await pick("fracturing-fog-batch" + ShellQuoting.ScriptExtension(_shell), _shell);
        if (string.IsNullOrWhiteSpace(path)) return;
        string text = ShellQuoting.Script(CommandText, _shell);
        try
        {
            // Windows PowerShell 5.1 reads a BOM-less .ps1 as ANSI; give it a BOM.
            var encoding = _shell == CommandShell.PowerShell
                ? new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true)
                : new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            System.IO.File.WriteAllText(path!, text, encoding);
            RunStatus = "Saved script: " + path;
        }
        catch (Exception ex) { RunStatus = "Could not save the script: " + ex.Message; }
    }

    private async Task RunAsync()
    {
        string? exe = RunExecutable();
        if (string.IsNullOrWhiteSpace(exe)) { RunStatus = "Cannot find the Fracturing Fog executable to run."; return; }

        var secret = PasswordNow();
        if (secret.Problem is { Length: > 0 }) { RunStatus = secret.Problem; return; }

        var args = new List<string> { "--batch" };
        args.AddRange(Composer.Args());
        var context = SynchronizationContext.Current;
        void OnUi(Action a) { if (context != null) context.Post(_ => a(), null); else a(); }

        _log.Clear();
        _log.Add("> " + CommandText, false);
        RunLog = _log.ToString();
        RunStatus = Composer.Remote ? "Waiting for the server…" : "Running…";
        RunProgress = 0;
        RunProgressText = "";
        IsRunning = true;
        _runCancel = new CancellationTokenSource();
        try
        {
            int? exit = await BatchProcessRunner.RunAsync(exe!, args, EnvironmentNow,
                (text, live) => OnUi(() => { _log.Add(text, live); RunLog = _log.ToString(); ReadProgress(text); }),
                _runCancel.Token, secret.Password);
            OnUi(() => RunStatus = exit switch
            {
                null => "Cancelled.",
                0    => "Finished (exit code 0).",
                _    => $"Failed (exit code {exit}).",
            });
        }
        catch (Exception ex)
        {
            OnUi(() => RunStatus = "Could not run: " + ex.Message);
        }
        finally
        {
            OnUi(() => IsRunning = false);
            _runCancel.Dispose();
            _runCancel = null;
        }
    }

    /// <summary>Host save-file picker (suggested file name → chosen path).</summary>
    public Func<string, Task<string?>>? SavePathRequested { get; set; }
    /// <summary>Host open-file picker for input paths, given the flag's value hint
    /// (<c>IN.exr</c>, <c>IN.kfr</c>) so the host can pick the file filter.</summary>
    public Func<string, Task<string?>>? OpenPathRequested { get; set; }

    // ── Library pickers (#995) ───────────────────────────────────────────────

    private Func<BatchFlagSource, FractalType?, IReadOnlyList<string>>? _namesProvider;
    private readonly Dictionary<(BatchFlagSource, FractalType?), IReadOnlyList<string>> _names = new();

    /// <summary>Host-supplied saved names for a library source (regions, themes
    /// compatible with the fractal, slideshow presets, scenes, remote
    /// connections / presets, L-System / flame presets). The fractal is null
    /// when the command renders a region (type unknown here).</summary>
    public Func<BatchFlagSource, FractalType?, IReadOnlyList<string>>? NamesProvider
    {
        get => _namesProvider;
        set { _namesProvider = value; _names.Clear(); Refresh(); }
    }

    /// <summary>The fractal a library list is filtered by. Regions filter only
    /// on an explicit --fractal (the implicit Mandelbrot default must not hide
    /// every other region); everything else follows the command's fractal.</summary>
    private FractalType? FilterFractal(BatchFlagSource source)
        => source == BatchFlagSource.Region && !Composer.IsSelected(BatchFlags.Fractal) ? null : Composer.Fractal;

    /// <summary>Saved names for <paramref name="source"/>, cached per fractal
    /// until the view is re-seeded. Section-header rows ("— X —") and blanks
    /// are dropped; a throwing provider yields no names.</summary>
    internal IReadOnlyList<string> NamesFor(BatchFlagSource source)
    {
        if (_namesProvider == null || source == BatchFlagSource.None) return Array.Empty<string>();
        var fractal = FilterFractal(source);
        if (!_names.TryGetValue((source, fractal), out var list))
        {
            try
            {
                list = (_namesProvider(source, fractal) ?? Array.Empty<string>())
                    .Where(n => !string.IsNullOrWhiteSpace(n) && !n.StartsWith('—'))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch { list = Array.Empty<string>(); }
            _names[(source, fractal)] = list;
        }
        return list;
    }

    /// <summary>Human name of a library, for "not found" notes.</summary>
    internal string LibraryLabel(BatchFlagSource source) => source switch
    {
        BatchFlagSource.Region           => FilterFractal(source) is FractalType rf ? $"saved {rf} regions" : "saved regions",
        BatchFlagSource.Theme            => FilterFractal(source) is FractalType f ? $"themes compatible with {f}" : "saved themes",
        BatchFlagSource.SlideshowConfig  => "slideshow presets",
        BatchFlagSource.Scene            => "saved scenes",
        BatchFlagSource.RemoteConnection => "saved connections",
        BatchFlagSource.RemotePreset     => "saved render presets",
        BatchFlagSource.LSystemPreset    => "L-System presets",
        BatchFlagSource.FlamePreset      => "flame presets",
        BatchFlagSource.ParamKey         => "--param keys",
        BatchFlagSource.LightingPreset   => "saved Lighting & FX presets",
        BatchFlagSource.Animation        => "saved animations",
        BatchFlagSource.AudioRecipe      => "audio recipe presets",
        BatchFlagSource.Watermark        => "saved watermarks",
        BatchFlagSource.EnvRecipe        => "environment recipes",
        BatchFlagSource.Equation         => FilterFractal(source) is FractalType ef ? $"saved {ef} equations" : "saved equations",
        _                                => "saved names",
    };

    /// <summary>A note when <paramref name="value"/> is not one of the saved
    /// names (empty when it is, or when there is no list to check against).</summary>
    internal string NotFoundNote(BatchFlagSource source, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var names = NamesFor(source);
        if (names.Count == 0 || names.Contains(value, StringComparer.OrdinalIgnoreCase)) return "";
        return $"'{value}' is not in the {LibraryLabel(source)}";
    }

    // ── Mode ─────────────────────────────────────────────────────────────────

    public IReadOnlyList<CommandModeOption> Modes { get; } = new[]
    {
        new CommandModeOption(BatchMode.Image,     "Image"),
        new CommandModeOption(BatchMode.Video,     "Video"),
        new CommandModeOption(BatchMode.Slideshow, "Slideshow"),
        new CommandModeOption(BatchMode.Scene,     "Scene"),
        new CommandModeOption(BatchMode.Regrade,   "Regrade EXR"),
        new CommandModeOption(BatchMode.Relight,   "Relight EXR"),
    };

    /// <summary>#2086 — the Mode segmented control.</summary>
    public IReadOnlyList<CommandSegmentItem> ModeItems => _modeItems ??= Modes
        .Select(m => new CommandSegmentItem(m.Label, () => Composer.Mode == m.Mode, () => SelectedMode = m,
            () => !Composer.Remote || (m.Mode is BatchMode.Image or BatchMode.Video && !Composer.UsesRenderPreset))).ToList();
    private IReadOnlyList<CommandSegmentItem>? _modeItems;

    /// <summary>#2086 — the Shell segmented control.</summary>
    public IReadOnlyList<CommandSegmentItem> ShellItems => _shellItems ??= Shells
        .Select(s => new CommandSegmentItem(s switch { CommandShell.PowerShell => "PowerShell", CommandShell.Cmd => "Cmd", _ => "Bash" },
            () => _shell == s, () => SelectedShell = s)).ToList();
    private IReadOnlyList<CommandSegmentItem>? _shellItems;

    public CommandModeOption SelectedMode
    {
        get => Modes.First(m => m.Mode == Composer.Mode);
        set { if (value != null) Composer.Mode = value.Mode; }
    }

    public bool IsRemote
    {
        get => Composer.Remote;
        set { if (value) RenderRemotely(null); else Composer.Remote = false; }
    }

    /// <summary>The flag carrying the mode's own value (slideshow / scene name,
    /// input .exr), or null for image / video.</summary>
    private string? ModeValueFlag => Composer.Mode switch
    {
        BatchMode.Slideshow => BatchFlags.Slideshow,
        BatchMode.Scene     => BatchFlags.Scene,
        BatchMode.Regrade   => BatchFlags.RegradeExr,
        BatchMode.Relight   => BatchFlags.RelightFrom,
        _                   => null,
    };

    public bool HasModeValue => ModeValueFlag != null && !Composer.Remote;

    public string ModeValueLabel => Composer.Mode switch
    {
        BatchMode.Slideshow => "Slideshow preset (blank = active preset)",
        BatchMode.Scene     => "Scene name",
        BatchMode.Regrade   => "Input .exr to regrade",
        BatchMode.Relight   => "Input AOV .exr to relight",
        _                   => "",
    };

    public bool ModeValueIsPath => Composer.Mode is BatchMode.Regrade or BatchMode.Relight;

    private BatchFlagSource ModeValueSource => Composer.Mode switch
    {
        BatchMode.Slideshow => BatchFlagSource.SlideshowConfig,
        BatchMode.Scene     => BatchFlagSource.Scene,
        _                   => BatchFlagSource.None,
    };

    /// <summary>Saved slideshow presets / scenes for the mode's name box.</summary>
    public IReadOnlyList<string> ModeValueSuggestions => NamesFor(ModeValueSource);
    public bool ModeValueIsName => HasModeValue && !ModeValueIsPath;

    public string ModeValue
    {
        get => ModeValueFlag is string f ? Composer.ValueOf(f) ?? "" : "";
        set
        {
            if (ModeValueFlag is not string f) return;
            if (string.IsNullOrWhiteSpace(value)) Composer.Clear(f);
            else Composer.Set(f, value);   // untrimmed: a trim would eat spaces mid-typing
        }
    }

    private async Task BrowseModeValueAsync()
    {
        if (OpenPathRequested is not { } pick) return;
        var path = await pick("IN.exr");
        if (!string.IsNullOrWhiteSpace(path)) ModeValue = path!;
    }

    // ── Command + validation ─────────────────────────────────────────────────

    private bool _useFullExePath;
    /// <summary>Lead with the full path to the running executable instead of the
    /// bare "FracturingFog" name.</summary>
    public bool UseFullExePath
    {
        get => _useFullExePath;
        set { this.RaiseAndSetIfChanged(ref _useFullExePath, value); Refresh(); }
    }

    private string ExecutableName()
    {
        if (!_useFullExePath) return "FracturingFog";
        string? path = Environment.ProcessPath;
        return string.IsNullOrWhiteSpace(path) ? "FracturingFog" : path;
    }

    private string _commandText = "";
    public string CommandText { get => _commandText; private set => this.RaiseAndSetIfChanged(ref _commandText, value); }

    private string _validationMessage = "";
    /// <summary>The parser's verdict on the current command.</summary>
    public string ValidationMessage { get => _validationMessage; private set => this.RaiseAndSetIfChanged(ref _validationMessage, value); }

    private bool _isValid;
    public bool IsValid
    {
        get => _isValid;
        private set { this.RaiseAndSetIfChanged(ref _isValid, value); this.RaisePropertyChanged(nameof(HasError)); }
    }
    public bool HasError => !_isValid;

    private string _hint = "";
    /// <summary>Non-fatal notes: placeholder output path, parked flags.</summary>
    public string Hint { get => _hint; private set { this.RaiseAndSetIfChanged(ref _hint, value); this.RaisePropertyChanged(nameof(HasHint)); } }
    public bool HasHint => _hint.Length > 0;

    private string _gapWarning = "";
    /// <summary>Live fx the last seed could not express (#362).</summary>
    public string GapWarning
    {
        get => _gapWarning;
        internal set { this.RaiseAndSetIfChanged(ref _gapWarning, value); this.RaisePropertyChanged(nameof(HasGaps)); }
    }
    public bool HasGaps => _gapWarning.Length > 0;

    private IReadOnlyList<EnvSetting> _environment = [];
    /// <summary>#1672 — the rendering switches the command sets in its environment
    /// prefix (seeded from the live session, or read back from a pasted command).</summary>
    public IReadOnlyList<EnvSetting> EnvironmentPrefix => _environment;

    private void Refresh()
    {
        CommandText = ShellQuoting.Join(ExecutableName(), Composer.Args(), _shell, EnvironmentNow);
        var error = Composer.Validate();
        IsValid = error == null;
        ValidationMessage = error == null ? "Valid command — the batch parser accepts it." : error;

        var notes = new List<string>();
        if (PasswordNow().Problem is { Length: > 0 } locked) notes.Add(locked);
        if (Composer.HasPlaceholderOutput)
            notes.Add("Set an output path (Output → --out) before running.");
        if (HasModeValue && NotFoundNote(ModeValueSource, ModeValue) is { Length: > 0 } missing)
            notes.Add(char.ToUpperInvariant(missing[0]) + missing[1..] + " — the batch will stop with 'not found'.");
        // #1576 — values with double quotes (a Math Plane scene) don't survive cmd or
        // Windows PowerShell 5.1; Run passes arguments directly, so it is unaffected.
        if (_shell != CommandShell.Bash && ShellQuoting.QuotedParamKeys(Composer.Args()) is { Count: > 0 } quoted)
            notes.Add($"--param {string.Join(", ", quoted)} holds double quotes: Run works, but cmd and Windows PowerShell 5.1 "
                      + "can't pass it from a copied line or script. Save the value to a file and use "
                      + $"--param {quoted[0]}=@file.txt.");
        notes.AddRange(ParkedNotes());
        Hint = string.Join(" ", notes);

        PublishRunState();
        this.RaisePropertyChanged(nameof(SelectedMode));
        this.RaisePropertyChanged(nameof(IsRemote));
        this.RaisePropertyChanged(nameof(HasModeValue));
        this.RaisePropertyChanged(nameof(ModeValueLabel));
        this.RaisePropertyChanged(nameof(ModeValueIsPath));
        this.RaisePropertyChanged(nameof(ModeValue));
        this.RaisePropertyChanged(nameof(ModeValueSuggestions));
        this.RaisePropertyChanged(nameof(ModeValueIsName));
        foreach (var g in Groups) g.Refresh();
        RebuildTokens();
        RebuildChecks();
        foreach (var s in ModeItems) s.Refresh();
        foreach (var s in ShellItems) s.Refresh();
        ApplyFilter();
        this.RaisePropertyChanged(nameof(SetFlagCount));
        this.RaisePropertyChanged(nameof(SetOnlyLabel));
        this.RaisePropertyChanged(nameof(GroupsHeader));
    }

    private void SeedFromLive()
    {
        int w = int.TryParse(Composer.ValueOf(BatchFlags.Width), out var cw) ? cw : BatchDefaults.Width;
        int h = int.TryParse(Composer.ValueOf(BatchFlags.Height), out var ch) ? ch : BatchDefaults.Height;
        var seed = _liveSeed?.Invoke(w, h);
        if (seed == null) return;
        _names.Clear();   // the libraries may have changed since the last look
        _environment = seed.Environment ?? [];   // #1672
        Composer.SeedLook(seed.Args);
        if (seed.Output is { } profile) Composer.SeedOutput(profile.EncodeToken, profile.VideoLosslessToken);   // #2081
        GapWarning = seed.Gaps.Count > 0
            ? "Not represented (rendered output will differ): " + string.Join("; ", seed.Gaps)
            : "";
        Refresh();
    }

    private void Copy()
    {
        if (!string.IsNullOrEmpty(CommandText)) _copy?.Invoke(CommandText);
    }

    internal async Task BrowseAsync(CommandFlagRowViewModel row)
    {
        string? path;
        if (row.Spec.PathIsInput)
        {
            if (OpenPathRequested is not { } open) return;
            path = await open(row.Spec.ValueHint ?? "PATH");
        }
        else
        {
            if (SavePathRequested is not { } save) return;
            path = await save(SuggestedOutputName());
        }
        if (!string.IsNullOrWhiteSpace(path)) row.Value = path!;
    }

    private string SuggestedOutputName()
    {
        if (Composer.Remote && Composer.Mode == BatchMode.Video && Composer.ValueOf(BatchFlags.Lossless) == "ffv1") return "render.mkv";
        if (Composer.Mode is BatchMode.Video or BatchMode.Slideshow or BatchMode.Scene) return "render.mp4";
        return Composer.IsSelected(BatchFlags.AovExr) ? "render.exr" : "render.png";
    }
}

/// <summary>One catalog group (Source, Output, Relief, ...) in the panel.</summary>
public sealed class CommandFlagGroupViewModel : ViewModelBase
{
    private readonly CommandBuilderViewModel? _owner;

    public CommandFlagGroupViewModel(BatchFlagGroup group, IEnumerable<CommandFlagRowViewModel> rows, CommandBuilderViewModel? owner = null)
    {
        _owner = owner;
        Group = group;
        Title = BatchFlagCatalog.GroupTitle(group);
        Rows = rows.ToList();
        foreach (var r in Rows) r.Group = this;
        ToggleCommand = ReactiveCommand.Create(() => { IsExpanded = !IsExpanded; });

        // Lights (#996): a sub-heading above each light's first row, so the 24
        // rows read as three lights rather than one flat list.
        foreach (var first in Rows.Where(r => r.Spec.LightNumber > 0).GroupBy(r => r.Spec.LightNumber).Select(g => g.First()))
            first.SectionTitle = first.Spec.LightNumber switch
            {
                1 => "Light 1 — key (on by default)",
                2 => "Light 2 — fill (off by default)",
                _ => "Light 3 — rim (off by default)",
            };
        _isExpanded = group is BatchFlagGroup.Source or BatchFlagGroup.Output;
    }

    public BatchFlagGroup Group { get; }
    public string Title { get; }
    public IReadOnlyList<CommandFlagRowViewModel> Rows { get; }

    public bool IsVisible => Rows.Any(r => r.IsVisible);

    private bool _isExpanded;
    /// <summary>Open in the compact layout (the wide layout lists every group open).</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded == value) return;
            this.RaiseAndSetIfChanged(ref _isExpanded, value);
            this.RaisePropertyChanged(nameof(Chevron));
            RefreshFilter();
        }
    }

    public string Chevron => _isExpanded ? "▾" : "▸";

    public ReactiveCommand<Unit, Unit> ToggleCommand { get; }

    /// <summary>Flags set in this group (the groups column's badge).</summary>
    public int SetCount => Rows.Count(r => r.IsSelected && r.IsVisible);
    public bool HasSetCount => SetCount > 0;
    /// <summary>A set flag in this group has a problem (yellow ⚠).</summary>
    public bool HasWarning => Rows.Any(r => r.IsVisible && r.IsSelected && r.StatusIsWarning);

    /// <summary>Some row passes the search / Set only filter.</summary>
    public bool HasShownRows => Rows.Any(r => r.IsShownWide);
    /// <summary>The header shows in the flag list (wide layout).</summary>
    public bool IsHeaderShownWide => HasShownRows;
    /// <summary>The header shows in the compact layout (collapsed groups too).</summary>
    public bool IsHeaderShownCompact => IsVisible && (_owner?.IsFiltering != true || HasShownRows);

    internal void RefreshFilter()
    {
        foreach (var r in Rows) r.RefreshFilter();
        this.RaisePropertyChanged(nameof(HasShownRows));
        this.RaisePropertyChanged(nameof(IsHeaderShownWide));
        this.RaisePropertyChanged(nameof(IsHeaderShownCompact));
    }

    /// <summary>"3 set" style badge for a collapsed group.</summary>
    public string Summary
    {
        get
        {
            int n = Rows.Count(r => r.IsSelected && r.IsVisible);
            return n == 0 ? "" : n + " set";
        }
    }

    internal void Refresh()
    {
        foreach (var r in Rows) r.Refresh();
        this.RaisePropertyChanged(nameof(IsVisible));
        this.RaisePropertyChanged(nameof(Summary));
        this.RaisePropertyChanged(nameof(SetCount));
        this.RaisePropertyChanged(nameof(HasSetCount));
        this.RaisePropertyChanged(nameof(HasWarning));
    }
}

/// <summary>One flag row: include checkbox + value editor + relation status.</summary>
public sealed class CommandFlagRowViewModel : ViewModelBase
{
    private readonly CommandBuilderViewModel _owner;
    private string _draft;

    public CommandFlagRowViewModel(BatchFlagSpec spec, CommandBuilderViewModel owner)
    {
        Spec = spec;
        _owner = owner;
        _draft = spec.Default ?? (spec.Kind == BatchFlagKind.Choice && spec.Choices.Length > 0 ? spec.Choices[0] : "");
        Description = BatchFlagCatalog.Describe(spec);
        BrowseCommand = ReactiveCommand.CreateFromTask(() => _owner.BrowseAsync(this));
        ClearCommand = ReactiveCommand.Create(() => { IsSelected = false; });
        FixCommand = ReactiveCommand.Create(() => { _owner.FixesFor(this).FirstOrDefault().Apply?.Invoke(); });
    }

    /// <summary>The group this row is listed under.</summary>
    public CommandFlagGroupViewModel Group { get; internal set; } = null!;

    /// <summary>⟲ — remove the flag from the command (#2086).</summary>
    public ReactiveCommand<Unit, Unit> ClearCommand { get; }
    /// <summary>The inline "Add it" fix for an unmet need.</summary>
    public ReactiveCommand<Unit, Unit> FixCommand { get; }
    public string FixLabel => _owner.FixesFor(this).FirstOrDefault().Label ?? "";
    public bool HasFix => FixLabel.Length > 0;

    /// <summary>The help text, one line (the full Describe() text is the tooltip).</summary>
    public string HelpLine => Spec.Help.ReplaceLineEndings(" ");

    /// <summary>Matches the search / Set only filter and applies in this mode.</summary>
    public bool IsShownWide => IsVisible && _owner.Matches(this);
    /// <summary>Compact layout: also needs its group open (unless filtering).</summary>
    public bool IsShownCompact => IsShownWide && (_owner.IsFiltering || Group?.IsExpanded != false);

    private bool _isCurrent;
    /// <summary>The row last jumped to from the command.</summary>
    public bool IsCurrent { get => _isCurrent; set => this.RaiseAndSetIfChanged(ref _isCurrent, value); }

    internal bool IsBlocked => _state.IsBlocked;

    /// <summary>A choice row's picked value, null when the flag is not set (the
    /// combo then shows the default as its placeholder).</summary>
    public string? ChoiceValue
    {
        get => IsSelected ? Composer.ValueOf(Spec.Name) : null;
        set { if (value != null) Value = value; }
    }

    public string ChoicePlaceholder => Spec.Default != null ? "default " + Spec.Default : "choose…";

    internal void RefreshFilter()
    {
        this.RaisePropertyChanged(nameof(IsShownWide));
        this.RaisePropertyChanged(nameof(IsShownCompact));
    }

    public BatchFlagSpec Spec { get; }
    private CommandComposer Composer => _owner.Composer;

    public string Name => Spec.Name;
    public string Description { get; }
    /// <summary>Watermark for an empty text box: the default the batch uses
    /// when the flag is left out, else the value shape (N, F, PATH, ...).</summary>
    public string Placeholder => Spec.Default != null ? "default " + Spec.Default
        : Spec.Repeatable && Spec.Example != null ? Spec.Example + "   (one per line)"
        : Spec.ValueHint?.Trim('"') ?? "";

    public bool IsSwitch => Spec.Kind == BatchFlagKind.Switch;
    public bool IsChoice => Spec.Kind == BatchFlagKind.Choice;
    public bool IsTextEntry => !IsSwitch && !IsChoice;
    /// <summary>A text value drawn from a saved library: an editable combo.</summary>
    public bool HasSuggestions => IsTextEntry && Spec.Source != BatchFlagSource.None && !Spec.Repeatable;
    /// <summary>A repeatable flag (--param): one value per line.</summary>
    public bool IsMultiLine => Spec.Repeatable;
    public bool IsPlainText => IsTextEntry && !HasSuggestions && !IsMultiLine;
    public IReadOnlyList<string> Suggestions => HasSuggestions ? _owner.NamesFor(Spec.Source) : Array.Empty<string>();
    public bool HasBrowse => Spec.Kind == BatchFlagKind.Path;
    public IReadOnlyList<string> Choices => Spec.Choices;

    public ReactiveCommand<Unit, Unit> BrowseCommand { get; }

    /// <summary>Sub-heading shown above this row (the first row of each light).</summary>
    public string SectionTitle { get; internal set; } = "";
    public bool HasSectionTitle => SectionTitle.Length > 0;

    public bool IsColor => Spec.Kind == BatchFlagKind.Color;

    /// <summary>Preview of a colour value (the default when unset / unparseable).</summary>
    public Color SwatchColor
    {
        get
        {
            string v = Composer.ValueOf(Spec.Name) ?? Spec.Default ?? "#FFFFFF";
            if (!BatchOptions.TryParseHexColor(v, out uint c) && !BatchOptions.TryParseHexColor(Spec.Default ?? "#FFFFFF", out c))
                c = 0xFFFFFFFFu;
            return Color.FromArgb((byte)(c >> 24), (byte)(c >> 16), (byte)(c >> 8), (byte)c);
        }
    }

    /// <summary>A problem with the value itself, checked with the parser's own
    /// grammar (number, integer, "x,y,z", hex colour) and the catalog range —
    /// including ranges the parser does not enforce. Empty when fine.</summary>
    public string ValueNote
    {
        get
        {
            if (!IsSelected || IsSwitch || IsChoice) return "";
            string v = Composer.ValueOf(Spec.Name) ?? "";
            if (Spec.Repeatable) return RepeatableNote(v);
            switch (Spec.Kind)
            {
                case BatchFlagKind.Int:
                    if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv)) return "expects a whole number";
                    return OutOfRange(iv) ? "outside " + BatchFlagCatalog.RangeText(Spec) : "";
                case BatchFlagKind.Double when Spec.Name is BatchFlags.X or BatchFlags.Y:
                    // #1233 — a centre also takes octuple-double limbs Hi|Lo|….
                    // #1860 — or a decimal of any length (the exact centre).
                    return BatchOptions.TryParseCoordinate(v, out _) ? "" : "expects a number, limbs Hi|Lo|… or a long decimal";
                case BatchFlagKind.Double:
                    if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv)) return "expects a number";
                    return OutOfRange(dv) ? "outside " + BatchFlagCatalog.RangeText(Spec) : "";
                case BatchFlagKind.Vector:
                    if (!BatchOptions.TryParseCsvDoubles(v, Spec.Arity, out var parts))
                        return $"expects {Spec.Arity} comma-separated numbers ({Placeholder})";
                    return parts.Any(OutOfRange) ? "each value must be within " + BatchFlagCatalog.RangeText(Spec) : "";
                case BatchFlagKind.Color:
                    return BatchOptions.TryParseHexColor(v, out _) ? "" : "expects a hex colour #RRGGBB or #AARRGGBB";
                default:
                    return string.IsNullOrWhiteSpace(v) ? "needs a value" : "";
            }
        }
    }

    /// <summary>--param lines: each KEY=VALUE, and a known key when the host
    /// supplied the key list.</summary>
    private string RepeatableNote(string stored)
    {
        var keys = _owner.NamesFor(Spec.Source);
        int n = 0;
        foreach (var line in CommandComposer.ValuesOf(Spec, stored))
        {
            n++;
            int eq = line.IndexOf('=');
            if (eq <= 0) return $"line {n}: expects KEY=VALUE (e.g. {Spec.Example})";
            string key = line[..eq].Trim();
            if (keys.Count > 0 && !keys.Contains(key, StringComparer.OrdinalIgnoreCase))
                return $"line {n}: unknown key '{key}'";
        }
        return "";
    }

    private bool OutOfRange(double v)
        => (Spec.Min is double lo && (v < lo || (Spec.MinExclusive && v == lo)))
        || (Spec.Max is double hi && v > hi);

    /// <summary>Include this flag in the command.</summary>
    public bool IsSelected
    {
        get => Composer.IsSelected(Spec.Name);
        set
        {
            if (value == IsSelected) return;
            if (value) Composer.Set(Spec.Name, IsSwitch ? null : _draft);
            else Composer.Clear(Spec.Name);
        }
    }

    /// <summary>The flag's value. Editing it selects the flag; clearing a free
    /// text value deselects it. An unselected text row shows empty (its default
    /// is the watermark) so it never looks set; a choice row shows its draft.</summary>
    public string Value
    {
        get => Composer.ValueOf(Spec.Name) ?? (IsChoice ? _draft : "");
        set
        {
            if (IsSwitch) return;
            // A header/blank pick from a combo is ignored.
            if (IsChoice && (value == null || !Spec.Choices.Contains(value))) return;
            _draft = value ?? "";
            if (IsTextEntry && string.IsNullOrWhiteSpace(_draft)) Composer.Clear(Spec.Name);
            else Composer.Set(Spec.Name, _draft);   // untrimmed: a trim would eat spaces mid-typing
        }
    }

    private CommandFlagState _state = new(true, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<string>());

    public bool IsVisible => _state.Applicable;
    /// <summary>Editable unless a flag in effect conflicts with it.</summary>
    public bool IsEditable => !_state.IsBlocked || IsSelected;

    /// <summary>Relation note: implied by / conflicts with / needs.</summary>
    public string Status
    {
        get
        {
            if (ValueNote is { Length: > 0 } vn) return vn;
            if (_state.IsBlocked) return "conflicts with " + string.Join(", ", _state.BlockedBy);
            if (_state.Missing.Count > 0) return "needs " + string.Join(", ", _state.Missing);
            if (HasSuggestions && IsSelected && _owner.NotFoundNote(Spec.Source, Composer.ValueOf(Spec.Name)) is { Length: > 0 } nf)
                return nf;
            if (_state.IsImplied && !IsSelected) return "implied by " + string.Join(", ", _state.ImpliedBy);
            return "";
        }
    }

    public bool HasStatus => Status.Length > 0;
    /// <summary>Conflicts / unmet needs are warnings (yellow); implications are info.</summary>
    public bool StatusIsWarning => ValueNote.Length > 0 || _state.IsBlocked || _state.Missing.Count > 0
        || (HasSuggestions && IsSelected && _owner.NotFoundNote(Spec.Source, Composer.ValueOf(Spec.Name)).Length > 0);

    internal void Refresh()
    {
        _state = Composer.StateOf(Spec);
        this.RaisePropertyChanged(nameof(IsSelected));
        this.RaisePropertyChanged(nameof(Value));
        this.RaisePropertyChanged(nameof(Suggestions));
        this.RaisePropertyChanged(nameof(SwatchColor));
        this.RaisePropertyChanged(nameof(IsVisible));
        this.RaisePropertyChanged(nameof(IsEditable));
        this.RaisePropertyChanged(nameof(Status));
        this.RaisePropertyChanged(nameof(HasStatus));
        this.RaisePropertyChanged(nameof(StatusIsWarning));
        this.RaisePropertyChanged(nameof(ChoiceValue));
        this.RaisePropertyChanged(nameof(FixLabel));
        this.RaisePropertyChanged(nameof(HasFix));
    }
}

/// <summary>#2086 — one button of a segmented control (mode, shell).</summary>
public sealed class CommandSegmentItem : ViewModelBase
{
    private readonly Func<bool> _isOn;
    private readonly Action _pick;

    private readonly Func<bool>? _isOffered;

    public CommandSegmentItem(string label, Func<bool> isOn, Action pick, Func<bool>? isOffered = null)
    {
        _isOffered = isOffered;
        Label = label;
        _isOn = isOn;
        _pick = pick;
    }

    public string Label { get; }

    public bool IsChecked
    {
        get => _isOn();
        set { if (value && !_isOn()) _pick(); this.RaisePropertyChanged(); }
    }

    /// <summary>#2506 — false for a mode a server does not render.</summary>
    public bool IsOffered => _isOffered?.Invoke() ?? true;

    internal void Refresh() { this.RaisePropertyChanged(nameof(IsChecked)); this.RaisePropertyChanged(nameof(IsOffered)); }
}

public enum CommandTokenKind { Executable, Mode, Flag, Value, Environment }

/// <summary>#2086 — one clickable piece of the command: a flag and its value.</summary>
public sealed class CommandTokenItem : ViewModelBase
{
    public CommandTokenItem(string flagText, string valueText, string flag, CommandTokenKind kind)
    {
        FlagText = flagText;
        ValueText = valueText;
        Flag = flag;
        Kind = kind;
    }

    public string FlagText { get; }
    public string ValueText { get; }
    public bool HasValue => ValueText.Length > 0;
    /// <summary>Canonical flag name ("" for the executable and loose values).</summary>
    public string Flag { get; }
    public CommandTokenKind Kind { get; }
    public bool IsFlag => Kind == CommandTokenKind.Flag;
    public bool IsMode => Kind is CommandTokenKind.Mode or CommandTokenKind.Executable;

    private bool _isCurrent;
    public bool IsCurrent { get => _isCurrent; set => this.RaiseAndSetIfChanged(ref _isCurrent, value); }

    public override string ToString() => HasValue ? FlagText + " " + ValueText : FlagText;
}

/// <summary>#2086 — one entry of the Checks list.</summary>
public sealed record CommandCheckItem(string Text, bool IsWarning, string ActionLabel, Action? Action)
{
    public bool HasAction => Action != null && ActionLabel.Length > 0;
}
