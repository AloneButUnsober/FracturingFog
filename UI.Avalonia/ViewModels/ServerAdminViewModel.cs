// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ServerAdminViewModel.cs
// The render server of this computer (#2508: a card of the Remote section; before that a window). Asks
// server.status while it is on screen. Start, restart and stop work on the --server process that this
// program started; a server started elsewhere is shown but left alone. The settings are written to
// server-config.json with Apply, and the server reads them when it starts.

using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reactive;
using System.Threading.Tasks;

using FracturingFog.Client;
using FracturingFog.Server;
using FracturingFog.Server.Protocol;
using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>A server process that this program started.</summary>
public interface IServerProcess
{
    bool HasExited { get; }
    int ExitCode { get; }
    /// <summary>Ends it and waits until it has gone.</summary>
    Task EndAsync();
}

public sealed class ServerAdminViewModel : PolledViewModel
{
    private IServerProcess? _own;
    private bool _starting;
    private DateTime _startedAt;

    public ServerAdminViewModel()
    {
        Config = ServerConfig.LoadOrDefault();
        try { FracturingFog.Models.UserWatermarkStore.Instance.Load(); } catch { }
        WatermarkNames = new ObservableCollection<string>(FracturingFog.Models.UserWatermarkStore.Instance.EnumerateNames());
        Reload();

        StartCommand   = ReactiveCommand.CreateFromTask(StartAsync);
        RestartCommand = ReactiveCommand.CreateFromTask(() => RestartAsync(asked: false));
        RestartAnywayCommand = ReactiveCommand.CreateFromTask(() => RestartAsync(asked: true));
        KillCommand    = ReactiveCommand.CreateFromTask(StopAsync);
        ApplyCommand   = ReactiveCommand.CreateFromTask(ApplyAsync);
        DiscardCommand = ReactiveCommand.Create(Reload);
        BrowseCertsDirCommand = ReactiveCommand.CreateFromTask(() => BrowseAsync("Folder for the server's certificates", p => CertsDir = p));
        BrowseLogDirCommand   = ReactiveCommand.CreateFromTask(() => BrowseAsync("Folder for the server's logs", p => LogDir = p));
        BrowseWorkDirCommand  = ReactiveCommand.CreateFromTask(() => BrowseAsync("Folder for the server's work files", p => WorkDir = p));
    }

    // Replaced by tests and by the pictures of the forms.
    public Func<int, Task<bool>> Listening { get; set; } = port => ServerInstanceProbe.IsListeningAsync("127.0.0.1", port);
    /// <summary>The server's own report; null when this computer has no client certificate to ask with.</summary>
    public Func<ServerConfig, Task<ConnectionCheckResult?>> Report { get; set; } = AskReportAsync;
    public Func<ServerConfig, IServerProcess?> Launch { get; set; } = OwnProcess.Start;

    /// <summary>Host folder picker (dialog title → path).</summary>
    public Func<string, Task<string?>>? FolderRequested { get; set; }

    /// <summary>The settings as saved.</summary>
    public ServerConfig Config { get; private set; }

    // Those the server started here was started with: after Apply it may still use an older port.
    private ServerConfig? _launched;
    private ServerConfig InUse => IsOwn && _launched is { } c ? c : Config;

    // ── Settings, as edited on screen ─────────────────────────────────────

    private int _port, _maxMinutes;
    private bool _allowOverride;
    private string _certsDir = "", _logDir = "", _workDir = "";
    private ServerWatermarkMode _watermarkMode;
    private string? _watermarkName;

    public int Port { get => _port; set => Edit(ref _port, value); }
    public int MaxMinutes { get => _maxMinutes; set => Edit(ref _maxMinutes, value); }
    public bool AllowOverride { get => _allowOverride; set => Edit(ref _allowOverride, value); }

    /// <summary>Empty: the usual folder below the program's data folder.</summary>
    public string CertsDir { get => _certsDir; set => Edit(ref _certsDir, value ?? ""); }
    public string LogDir { get => _logDir; set => Edit(ref _logDir, value ?? ""); }
    public string WorkDir { get => _workDir; set => Edit(ref _workDir, value ?? ""); }

    public ObservableCollection<string> WatermarkNames { get; }
    public ServerWatermarkMode WatermarkMode { get => _watermarkMode; set => Edit(ref _watermarkMode, value); }
    public string? ServerCustomWatermarkName { get => _watermarkName; set => Edit(ref _watermarkName, value); }

    /// <summary>The watermark choice as the position in "Default | Custom | Client's".</summary>
    public int WatermarkChoice { get => (int)WatermarkMode; set { if (value is >= 0 and <= 2) WatermarkMode = (ServerWatermarkMode)value; } }
    public bool IsWatermarkModeCustom => WatermarkMode == ServerWatermarkMode.Custom;
    public string WatermarkHint => WatermarkMode switch
    {
        ServerWatermarkMode.Custom => "The server puts this watermark on every picture.",
        ServerWatermarkMode.Client => "The watermark that comes with the request; without one, as Default.",
        _ => "As the region or the theme says, with a contrast that fits the picture.",
    };

    public string FoldersText
    {
        get
        {
            int own = (CertsDir.Trim() != "" ? 1 : 0) + (LogDir.Trim() != "" ? 1 : 0) + (WorkDir.Trim() != "" ? 1 : 0);
            return own == 0 ? "certificates, logs, work: the usual places" : $"certificates, logs, work: {own} of 3 chosen by you";
        }
    }

    private void Edit<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        if (Equals(field, value)) return;
        field = value;
        this.RaisePropertyChanged(name);
        foreach (var n in new[] { nameof(IsEdited), nameof(WatermarkChoice), nameof(IsWatermarkModeCustom), nameof(WatermarkHint), nameof(FoldersText) })
            this.RaisePropertyChanged(n);
    }

    /// <summary>Something differs from the saved settings.</summary>
    public bool IsEdited => Port != Config.Port || MaxMinutes != Config.MaxMinutes || AllowOverride != Config.AllowOverride
        || Folder(CertsDir) != Folder(Config.ServerCertsDir) || Folder(LogDir) != Folder(Config.LogDir) || Folder(WorkDir) != Folder(Config.WorkDir)
        || WatermarkMode != Config.WatermarkMode || Folder(ServerCustomWatermarkName) != Folder(Config.ServerCustomWatermarkName);

    // Empty means "the usual place": saved as null, so that no empty path is ever made into a folder.
    private static string? Folder(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private void Reload()
    {
        Port = Config.Port; MaxMinutes = Config.MaxMinutes; AllowOverride = Config.AllowOverride;
        CertsDir = Config.ServerCertsDir ?? ""; LogDir = Config.LogDir ?? ""; WorkDir = Config.WorkDir ?? "";
        WatermarkMode = Config.WatermarkMode; ServerCustomWatermarkName = Config.ServerCustomWatermarkName;
    }

    private async Task BrowseAsync(string title, Action<string> assign)
    {
        if (FolderRequested is { } pick && await pick(title) is { Length: > 0 } path) assign(path);
    }

    // ── State ─────────────────────────────────────────────────────────────

    private ServerStatusDto? _status;
    private bool _online;
    private string _problem = "", _message = "", _stateText = "Not asked yet";
    private DotKind _stateKind;
    private bool _asksStop, _asksRestart;

    /// <summary>Something listens on the server's port.</summary>
    public bool IsOnline { get => _online; private set { if (_online == value) return; _online = value; RaiseState(); } }
    public DotKind StateKind { get => _stateKind; private set => this.RaiseAndSetIfChanged(ref _stateKind, value); }
    public string StateText { get => _stateText; private set => this.RaiseAndSetIfChanged(ref _stateText, value); }

    /// <summary>This program started the running server, so it can stop it.</summary>
    public bool IsOwn => _own is { HasExited: false };
    public bool CanStart => !IsOnline && !IsOwn;
    public bool CanRestart => IsOwn;
    /// <summary>A server runs that this window did not start.</summary>
    public bool IsForeign => IsOnline && !IsOwn;

    public bool HasReport => _status != null;
    public string RunningFor => _status is { } s ? ConnectionItemViewModel.Span(s.UptimeSeconds) : "";
    public int InFlight => _status?.InFlight ?? 0;
    public string InFlightText => _status is { } s ? N(s.InFlight) : "";
    public string QueueText => _status is { QueueDepth: > 0 } s ? $"rendering now, of {N(s.QueueDepth)} at once" : "rendering now";
    public string Completed => _status is { } s ? N(s.Completed) : "";
    public string Failed => _status is { } s ? N(s.Failed) : "";
    public string LongestJob => _status is { } s ? ConnectionItemViewModel.Span(s.MaxMinutes * 60L) : "";

    /// <summary>The last error the server had, or why it could not be asked.</summary>
    public string Problem { get => _problem; private set { this.RaiseAndSetIfChanged(ref _problem, value); this.RaisePropertyChanged(nameof(HasProblem)); } }
    public bool HasProblem => Problem.Length > 0;

    /// <summary>What the last button did.</summary>
    public string Message { get => _message; private set { this.RaiseAndSetIfChanged(ref _message, value); this.RaisePropertyChanged(nameof(HasMessage)); } }
    public bool HasMessage => Message.Length > 0;

    /// <summary>The question before the server is stopped.</summary>
    public bool AsksStop { get => _asksStop; set => this.RaiseAndSetIfChanged(ref _asksStop, value); }
    /// <summary>The question before a restart that would end renders.</summary>
    public bool AsksRestart { get => _asksRestart; set => this.RaiseAndSetIfChanged(ref _asksRestart, value); }
    public string LossText => InFlight switch
    {
        0 => "No render is running.",
        1 => "A render is running. It is lost.",
        _ => $"{InFlight} renders are running. They are lost.",
    };

    private static string N(long v) => v.ToString("#,0", CultureInfo.InvariantCulture);

    private void RaiseState()
    {
        foreach (var n in new[] { nameof(IsOnline), nameof(IsOwn), nameof(CanStart), nameof(CanRestart), nameof(IsForeign), nameof(HasReport), nameof(RunningFor),
                     nameof(InFlight), nameof(InFlightText), nameof(QueueText), nameof(Completed), nameof(Failed), nameof(LongestJob), nameof(LossText) })
            this.RaisePropertyChanged(n);
    }

    // The tray icon alone does not need it fresh: every question is a new mutual-TLS connection.
    protected override int Seconds => _starting ? 1 : _trayWatches && !IsWatchedBy(2) ? 20 : 5;

    protected override async Task AskAsync()
    {
        // The port first: it costs next to nothing.
        var used = InUse;
        bool on = await Listening(used.Port).ConfigureAwait(true);
        ConnectionCheckResult? report = on ? await Report(used).ConfigureAwait(true) : null;
        bool ended = _own is { HasExited: true };
        _status = report?.Status;
        IsOnline = on;
        if (on)
        {
            _starting = false;
            Problem = report == null ? ""
                : report.Status is { } s ? s.LastErrorMessage is { Length: > 0 } m ? $"Last error: {m}" + (s.LastErrorCode is { Length: > 0 } c ? $" ({c})" : "") : ""
                : report.Problem;
            (StateKind, StateText) = report is { Status: null } ? (DotKind.Attention, $"Listening on port {used.Port}, but it does not answer")
                : InFlight > 0 ? (DotKind.Busy, $"Rendering, on port {used.Port}")
                : (DotKind.Good, $"Running on port {used.Port}");
        }
        else if (ended && _starting)
        {
            _starting = false;
            Problem = $"The server stopped right after its start (code {_own!.ExitCode}). Its log folder says why.";
            (StateKind, StateText) = (DotKind.Attention, "Did not start");
        }
        else if (_starting && DateTime.UtcNow - _startedAt < TimeSpan.FromSeconds(30)) (StateKind, StateText) = (DotKind.Busy, "Starting…");
        else if (IsOwn)
        {
            _starting = false;
            (StateKind, StateText) = (DotKind.Attention, $"Started, but nothing listens on port {used.Port}");
        }
        else if (StateText != "Did not start") { Problem = ""; (StateKind, StateText) = (DotKind.Idle, "Off"); }
        if (ended) _own = null;
        RaiseState();
    }

    private static async Task<ConnectionCheckResult?> AskReportAsync(ServerConfig config)
    {
        string dir = config.EffectiveCertsDir(), client = Path.Combine(dir, "client.pfx"), ca = Path.Combine(dir, "ca.pfx");
        if (!File.Exists(client) || !File.Exists(ca)) return null;
        return await ConnectionCheck.RunAsync(new FFClientConnection.ConnectOptions
        {
            Host = "127.0.0.1", Port = config.Port, ClientCertPath = client, ServerCaCertPath = ca,
        }).ConfigureAwait(false);
    }

    // ── The tray icon (#2510) ─────────────────────────────────────────────

    private bool _trayWatches, _asksStopHere;

    /// <summary>The icon in the tray shows the state, so the server is asked now and then without this page.</summary>
    internal bool TrayWatches
    {
        get => _trayWatches;
        set { if (_trayWatches == value) return; _trayWatches = value; if (value) Watch(); else Unwatch(); }
    }

    /// <summary>Puts the icon in the tray or takes it away; set by the shell.</summary>
    public Action<bool>? TrayRequested { get; set; }

    public bool ShowsTray
    {
        get => Services.ServerTray.Wanted;
        set
        {
            if (ShowsTray == value) return;
            Services.ServerTray.Wanted = value;
            TrayRequested?.Invoke(value);
            this.RaisePropertyChanged();
        }
    }
    public string TrayNote => Services.ServerTray.SystemNote;

    /// <summary>The question on the page itself, for a stop that was asked for in the tray.</summary>
    public bool AsksStopHere { get => _asksStopHere; set => this.RaiseAndSetIfChanged(ref _asksStopHere, value); }

    /// <summary>Stops the server unless a render would be lost; then it asks on the page and returns false.</summary>
    public async Task<bool> StopOrAskAsync()
    {
        await PollOnceAsync();   // the tray's picture of it may be 20 seconds old
        if (InFlight > 0) { AsksRestart = false; AsksStopHere = true; return false; }
        await StopAsync();
        return true;
    }

    /// <summary>As <see cref="StopOrAskAsync"/>, for a restart.</summary>
    public async Task<bool> RestartOrAskAsync()
    {
        await PollOnceAsync();
        AsksStopHere = false;
        await RestartAsync(asked: false);
        return !AsksRestart;
    }

    // ── Start, restart, stop ──────────────────────────────────────────────

    private async Task StartAsync()
    {
        Message = "";
        if (IsOnline || IsOwn) return;
        await SpawnAsync();
    }

    private async Task RestartAsync(bool asked)
    {
        Message = "";
        if (!IsOwn) return;
        if (InFlight > 0 && !asked) { AsksRestart = true; return; }
        AsksRestart = false;
        await _own!.EndAsync();
        await SpawnAsync();
    }

    private async Task StopAsync()
    {
        AsksStop = AsksStopHere = false;
        Message = "";
        if (!IsOwn) return;
        await _own!.EndAsync();
        _own = null;
        _starting = false;
        await PollOnceAsync();
    }

    private async Task SpawnAsync()
    {
        Problem = "";
        StateText = "";   // a failed start before this one is over
        try { _own = Launch(_launched = Config); }
        catch (Exception ex) { _own = null; Problem = "The server cannot be started: " + ex.Message; }
        if (_own == null)
        {
            if (Problem == "") Problem = "The server cannot be started.";
            (StateKind, StateText) = (DotKind.Attention, "Did not start");
            RaiseState();
            return;
        }
        _starting = true;
        _startedAt = DateTime.UtcNow;
        await PollOnceAsync();
    }

    private async Task ApplyAsync()
    {
        // From the file: a cluster master on this computer writes its limits there as well.
        var c = Config = ServerConfig.LoadOrDefault();
        c.Port = Port; c.MaxMinutes = MaxMinutes; c.AllowOverride = AllowOverride;
        c.ServerCertsDir = Folder(CertsDir); c.LogDir = Folder(LogDir); c.WorkDir = Folder(WorkDir);
        c.WatermarkMode = WatermarkMode; c.ServerCustomWatermarkName = Folder(ServerCustomWatermarkName);
        try { c.Save(); }
        catch (Exception ex) { Message = "The settings could not be saved: " + ex.Message; return; }
        this.RaisePropertyChanged(nameof(IsEdited));

        // A running server read its settings when it started.
        if (IsOwn && InFlight == 0) { await RestartAsync(asked: true); Message = "Saved, and the server was started again with it."; }
        else if (IsOwn) Message = "Saved. A render is running: press Restart when it is done to use the new settings.";
        else if (IsOnline) Message = "Saved. The running server was not started here: stop it where it was started, then start it again.";
        else { Message = "Saved. The server uses it from its next start."; await PollOnceAsync(); }
    }

    public ReactiveCommand<Unit, Unit> StartCommand { get; }
    public ReactiveCommand<Unit, Unit> RestartCommand { get; }
    public ReactiveCommand<Unit, Unit> RestartAnywayCommand { get; }
    public ReactiveCommand<Unit, Unit> KillCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }
    public ReactiveCommand<Unit, Unit> DiscardCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseCertsDirCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseLogDirCommand { get; }
    public ReactiveCommand<Unit, Unit> BrowseWorkDirCommand { get; }

    /// <summary>What the server is started with.</summary>
    internal static string[] Arguments(ServerConfig c)
    {
        string I(int v) => v.ToString(CultureInfo.InvariantCulture);
        string[] a = ["--server", "--port", I(c.Port), "--max-minutes", I(c.MaxMinutes)];
        return c.AllowOverride ? [.. a, "--allow-override"] : a;
    }

    private sealed class OwnProcess(Process p) : IServerProcess
    {
        public static IServerProcess? Start(ServerConfig c)
        {
            var psi = new ProcessStartInfo
            {
                FileName = Environment.ProcessPath ?? "FracturingFog.exe",
                UseShellExecute = true,   // its own console window, with its log
                WindowStyle = ProcessWindowStyle.Normal,
            };
            foreach (var a in Arguments(c)) psi.ArgumentList.Add(a);
            return Process.Start(psi) is { } p ? new OwnProcess(p) : null;
        }

        public bool HasExited { get { try { return p.HasExited; } catch (InvalidOperationException) { return true; } } }
        public int ExitCode { get { try { return p.ExitCode; } catch (InvalidOperationException) { return -1; } } }

        public async Task EndAsync()
        {
            try
            {
                if (p.HasExited) return;
                p.Kill(entireProcessTree: false);
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception ex) when (ex is InvalidOperationException or TimeoutException or System.ComponentModel.Win32Exception) { }
        }
    }
}
