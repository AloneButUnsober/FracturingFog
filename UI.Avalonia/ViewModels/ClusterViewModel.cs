// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/ClusterViewModel.cs
// #2508 (board 50) — the Cluster part of the Remote section, in place of the windows for the dashboard,
// the job list, a job and a worker. One connection to the master per refresh brings the workers, the jobs
// and the tiles of the chosen job. It needs the admin certificate that a master makes on its first start
// (cluster-certs\admin.pfx below the program's data folder).

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Media;

using FracturingFog.Client;
using FracturingFog.Server;
using FracturingFog.Server.Cluster.Protocol;
using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>This computer has no admin certificate for a cluster.</summary>
public sealed class NoAdminCertificateException() : Exception("This computer has no admin certificate for a cluster.");

/// <summary>A worker's colour in the tile map.</summary>
public sealed record WorkerColour(string Name, IBrush Brush);

public sealed class ClusterViewModel : PolledViewModel
{
    /// <summary>The master's names for a job's states, in the order a job goes through them.</summary>
    internal static readonly string[] States = ["queued", "planning", "rendering", "merging", "ready", "failed", "cancelled"];

    private const string AllJobs = "All jobs", Unfinished = "Not finished";

    public ClusterViewModel()
    {
        _port = ServerConfig.LoadOrDefault().Port;
        Connect = ConnectAsync;
        Master = new MasterConfigViewModel(() => Connect());
        QuiesceCommand = ReactiveCommand.CreateFromTask(() => ActAsync(async (c, w, ct) =>
        {
            await c.SetWorkerQuiescedAsync(w.Id, true, ct);
            return $"{w.Name} gets no new tiles. It finishes the ones it has.";
        }));
        ResumeCommand = ReactiveCommand.CreateFromTask(() => ActAsync(async (c, w, ct) =>
        {
            await c.SetWorkerQuiescedAsync(w.Id, false, ct);
            return $"{w.Name} gets tiles again.";
        }));
        KillCommand = ReactiveCommand.CreateFromTask(() => ActAsync(async (c, w, ct) =>
        {
            AsksKill = false;
            return (await c.KillWorkerAsync(w.Id, ct)).Removed ? $"{w.Name} was removed." : $"{w.Name} was not in the cluster any more.";
        }));
        CloseWorkerCommand = ReactiveCommand.Create(() => { SelectedWorker = null; OpenWorker = null; });
        CloseJobCommand = ReactiveCommand.Create(() => { SelectedJob = null; OpenJob = null; });
    }

    /// <summary>Opens the connection to the master; replaced by tests and by the pictures of the forms.</summary>
    public Func<Task<IClusterAdmin>> Connect { get; set; }

    private async Task<IClusterAdmin> ConnectAsync()
    {
        string dir = Path.Combine(ServerConfig.AppDataDir(), "cluster-certs"), admin = Path.Combine(dir, "admin.pfx"), ca = Path.Combine(dir, "ca.pfx");
        if (!File.Exists(admin) || !File.Exists(ca)) throw new NoAdminCertificateException();
        using var limit = new CancellationTokenSource(Patience);
        return await FFAdminConnection.ConnectAsync(new FFClientConnection.ConnectOptions
        {
            Host = Host, Port = Port, ClientCertPath = admin, ServerCaCertPath = ca,
        }, limit.Token);
    }

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    // ── Which master, which jobs ──────────────────────────────────────────

    private string _host = "127.0.0.1", _filter = AllJobs;
    private int _port, _limit = 50;

    public string Host { get => _host; set { if (Set(ref _host, (value ?? "").Trim(), nameof(Host))) Moved(); } }
    public int Port { get => _port; set { if (Set(ref _port, value, nameof(Port))) Moved(); } }

    /// <summary>"All jobs", "Not finished", or one state.</summary>
    public IReadOnlyList<string> JobFilters { get; } = [AllJobs, Unfinished, .. States.Select(ClusterJobRow.Words)];
    public string JobFilter { get => _filter; set { if (value != null && Set(ref _filter, value, nameof(JobFilter))) AskAgain(); } }

    /// <summary>At most this many jobs, the newest.</summary>
    public int JobLimit { get => _limit; set { if (Set(ref _limit, Math.Clamp(value, 1, 500), nameof(JobLimit))) AskAgain(); } }

    private bool Set<T>(ref T field, T value, string name)
    {
        if (Equals(field, value)) return false;
        field = value;
        this.RaisePropertyChanged(name);
        return true;
    }

    // Another master: what is on screen belongs to the one before.
    private void Moved()
    {
        Clear();
        Master.Forget();
        (StateKind, StateText) = (DotKind.Idle, "Not asked yet");
        AskAgain();
    }

    private void AskAgain() { if (IsWatched) _ = PollOnceAsync(); }

    private void Clear()
    {
        Workers.Clear(); Jobs.Clear();
        SelectedWorker = null; OpenWorker = null; SelectedJob = null; OpenJob = null;
        IsOnline = false;
        Message = "";
    }

    // ── State ─────────────────────────────────────────────────────────────

    private DotKind _stateKind;
    private string _stateText = "Not asked yet", _problem = "", _message = "", _jobsText = "";
    private bool _online, _noCertificate, _asksKill;
    private int _live, _heartbeat, _working, _unfinished;
    private long _clock;

    public DotKind StateKind { get => _stateKind; private set => this.RaiseAndSetIfChanged(ref _stateKind, value); }
    public string StateText { get => _stateText; private set => this.RaiseAndSetIfChanged(ref _stateText, value); }
    public bool IsOnline { get => _online; private set => this.RaiseAndSetIfChanged(ref _online, value); }
    /// <summary>There is no admin certificate, so no cluster can be asked.</summary>
    public bool HasNoCertificate { get => _noCertificate; private set => this.RaiseAndSetIfChanged(ref _noCertificate, value); }
    public string Problem { get => _problem; private set { this.RaiseAndSetIfChanged(ref _problem, value); this.RaisePropertyChanged(nameof(HasProblem)); } }
    public bool HasProblem => Problem.Length > 0;

    public int LiveWorkers { get => _live; private set => this.RaiseAndSetIfChanged(ref _live, value); }
    public int TilesInFlight { get => _working; private set => this.RaiseAndSetIfChanged(ref _working, value); }
    public int JobsAtWork { get => _unfinished; private set => this.RaiseAndSetIfChanged(ref _unfinished, value); }
    public string Heartbeat => $"{_heartbeat} s";
    /// <summary>The master's clock, in this computer's time zone.</summary>
    public string MasterClock => _clock <= 0 ? "" : DateTimeOffset.FromUnixTimeSeconds(_clock).ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    public string JobsText { get => _jobsText; private set => this.RaiseAndSetIfChanged(ref _jobsText, value); }

    public ObservableCollection<ClusterWorkerRow> Workers { get; } = new();
    public ObservableCollection<ClusterJobRow> Jobs { get; } = new();

    public MasterConfigViewModel Master { get; }

    // While a chosen job runs, its tiles are followed more closely.
    protected override int Seconds => OpenJob is { IsOver: false, IsGone: false } ? 2 : 5;

    protected override async Task AskAsync()
    {
        string host = Host; int port = Port;
        try
        {
            await using var c = await Connect().ConfigureAwait(true);
            using var limit = new CancellationTokenSource(Patience);
            var status = await c.GetClusterStatusAsync(50, limit.Token).ConfigureAwait(true);
            string? one = States.FirstOrDefault(s => ClusterJobRow.Words(s) == JobFilter);
            var jobs = await c.ListJobsAsync(JobLimit, JobFilter != Unfinished, one, limit.Token).ConfigureAwait(true);
            var map = OpenJob is { } j && !(j.IsOver && _mapIsFinal) ? await TilesAsync(c, j.Id, limit.Token).ConfigureAwait(true) : null;
            if (host != Host || port != Port) return;   // asked another master meanwhile; its answer follows

            Show(status);
            Show(jobs);
            if (map != null && map.JobId == OpenJob?.Id) Show(map);
            HasNoCertificate = false;
            Problem = "";
            IsOnline = true;
            (StateKind, StateText) = LiveWorkers == 0 ? (DotKind.Attention, $"Master {host}:{port}, no live worker")
                : (TilesInFlight > 0 ? DotKind.Busy : DotKind.Good, $"Master {host}:{port}, {LiveWorkers} live worker{(LiveWorkers == 1 ? "" : "s")}");
        }
        catch (NoAdminCertificateException)
        {
            Clear();
            HasNoCertificate = true;
            Problem = "";
            (StateKind, StateText) = (DotKind.Idle, "No admin certificate on this computer");
        }
        catch (Exception ex)
        {
            if (host != Host || port != Port) return;
            // The last answer stays readable, but the dot says that it is old.
            HasNoCertificate = false;
            IsOnline = false;
            Problem = Why(ex);
            (StateKind, StateText) = (DotKind.Attention, $"No answer from {host}:{port}");
        }
    }

    private string Why(Exception ex) => ex is OperationCanceledException
        ? $"No answer from {Host}:{Port} within {Patience.TotalSeconds:0} seconds. Check the address, the port and the firewall."
        : ConnectionCheck.Explain(ex, connected: false, new FFClientConnection.ConnectOptions { Host = Host, Port = Port, ClientCertPath = "" });

    private void Show(ClusterStatusDto s)
    {
        _heartbeat = s.HeartbeatIntervalSeconds <= 0 ? 5 : s.HeartbeatIntervalSeconds;
        _clock = s.ServerUnixSeconds;
        this.RaisePropertyChanged(nameof(Heartbeat));
        this.RaisePropertyChanged(nameof(MasterClock));
        LiveWorkers = s.LiveWorkerCount;
        TilesInFlight = s.Workers.Sum(w => w.TilesInFlight);
        JobsAtWork = s.Jobs.Count(j => !ClusterJobRow.Over(j.JobState));
        Renew(Workers, s.Workers, w => w.WorkerId, r => r.Id, w => new ClusterWorkerRow(w, _clock, _heartbeat), (r, w) => r.Update(w, _clock, _heartbeat));
        if (SelectedWorker is { IsGone: true }) SelectedWorker = null;   // its details stay open and say so
        RaiseWorker();
    }

    private void Show(JobListDto d)
    {
        var before = OpenJob;
        Renew(Jobs, d.Jobs, j => j.JobId, r => r.Id, j => new ClusterJobRow(j), (r, j) => r.Update(j));
        if (SelectedJob is { IsGone: true }) SelectedJob = null;
        this.RaisePropertyChanged(nameof(OpenJob));
        JobsText = d.Jobs.Count == d.TotalCount ? $"{d.TotalCount} in all" : $"{d.Jobs.Count} shown, {d.TotalCount} in all";
    }

    // Keeps the rows that are still there, in the master's order.
    private static void Renew<TRow, TDto>(ObservableCollection<TRow> rows, IReadOnlyList<TDto> now, Func<TDto, string> id, Func<TRow, string> rowId,
        Func<TDto, TRow> make, Action<TRow, TDto> update) where TRow : ClusterRow
    {
        var old = rows.ToDictionary(rowId);
        var next = new List<TRow>();
        foreach (var d in now)
        {
            if (old.Remove(id(d), out var r)) update(r, d);
            else r = make(d);
            next.Add(r);
        }
        foreach (var r in old.Values) { r.Gone(); rows.Remove(r); }
        for (int i = 0; i < next.Count; i++)
        {
            if (i < rows.Count && ReferenceEquals(rows[i], next[i])) continue;
            int at = rows.IndexOf(next[i]);
            if (at >= 0) rows.Move(at, i); else rows.Insert(i, next[i]);
        }
    }

    // ── The chosen worker ─────────────────────────────────────────────────

    private ClusterWorkerRow? _worker, _openWorker;

    /// <summary>The chosen row of the table.</summary>
    public ClusterWorkerRow? SelectedWorker
    {
        get => _worker;
        set
        {
            if (_worker == value) return;
            this.RaiseAndSetIfChanged(ref _worker, value);
            if (value == null) return;
            OpenWorker = value;
        }
    }

    /// <summary>The worker whose details are open. It stays when the worker goes, and says so.</summary>
    public ClusterWorkerRow? OpenWorker
    {
        get => _openWorker;
        private set
        {
            if (_openWorker == value) return;
            this.RaiseAndSetIfChanged(ref _openWorker, value);
            Message = ""; AsksKill = false;
            RaiseWorker();
        }
    }
    public bool HasOpenWorker => OpenWorker != null;
    public bool CanQuiesce => OpenWorker is { IsGone: false, IsQuiesced: false };
    public bool CanResume => OpenWorker is { IsGone: false, IsQuiesced: true };
    public bool CanKill => OpenWorker is { IsGone: false };

    private void RaiseWorker()
    {
        foreach (var n in new[] { nameof(HasOpenWorker), nameof(CanQuiesce), nameof(CanResume), nameof(CanKill) }) this.RaisePropertyChanged(n);
    }

    /// <summary>The question before a worker is removed.</summary>
    public bool AsksKill { get => _asksKill; set => this.RaiseAndSetIfChanged(ref _asksKill, value); }

    /// <summary>What the last button did to the worker.</summary>
    public string Message { get => _message; private set { this.RaiseAndSetIfChanged(ref _message, value); this.RaisePropertyChanged(nameof(HasMessage)); } }
    public bool HasMessage => Message.Length > 0;

    private async Task ActAsync(Func<IClusterAdmin, ClusterWorkerRow, CancellationToken, Task<string>> act)
    {
        if (OpenWorker is not { IsGone: false } w) return;
        string said;
        try
        {
            await using var c = await Connect().ConfigureAwait(true);
            using var limit = new CancellationTokenSource(Patience);
            said = await act(c, w, limit.Token).ConfigureAwait(true);
        }
        catch (Exception ex) { said = ex is NoAdminCertificateException ? ex.Message : Why(ex); }
        await PollOnceAsync().ConfigureAwait(true);
        if (OpenWorker == w) Message = said;
    }

    // ── The chosen job and its tiles ──────────────────────────────────────

    private ClusterJobRow? _job, _openJob;
    private TileMap? _map;
    private bool _mapIsFinal;
    private string _tilesText = "";
    private readonly Dictionary<string, Color> _colours = new();

    // Told apart by lightness as well as by hue, no red against green. Yellow means "needs attention".
    private static readonly Color[] s_colours = [.. new[] { "#5B93FF", "#F0932B", "#8E5AAE", "#5FD3E0", "#9C6B3F", "#F0B0D0", "#3D55A8", "#DADADA" }.Select(Color.Parse)];

    public ClusterJobRow? SelectedJob
    {
        get => _job;
        set
        {
            if (_job == value) return;
            this.RaiseAndSetIfChanged(ref _job, value);
            if (value != null) OpenJob = value;
        }
    }

    /// <summary>The job whose details are open.</summary>
    public ClusterJobRow? OpenJob
    {
        get => _openJob;
        private set
        {
            if (_openJob == value) return;
            this.RaiseAndSetIfChanged(ref _openJob, value);
            this.RaisePropertyChanged(nameof(HasOpenJob));
            Map = null; TilesText = ""; _mapIsFinal = false;
            Legend.Clear();
            if (value != null) AskAgain();
        }
    }
    public bool HasOpenJob => OpenJob != null;

    public TileMap? Map { get => _map; private set => this.RaiseAndSetIfChanged(ref _map, value); }
    /// <summary>What the tile map shows, in words.</summary>
    public string TilesText { get => _tilesText; private set => this.RaiseAndSetIfChanged(ref _tilesText, value); }
    public ObservableCollection<WorkerColour> Legend { get; } = new();

    // A job the master has dropped meanwhile has no tiles; that is not a failure of the whole answer.
    private static async Task<JobTileMapDto?> TilesAsync(IClusterAdmin c, string job, CancellationToken ct)
    {
        try { return await c.GetJobTileMapAsync(job, ct).ConfigureAwait(true); }
        catch (FFServerException) { return null; }
    }

    private void Show(JobTileMapDto d)
    {
        string Name(string id) => Workers.FirstOrDefault(w => w.Id == id)?.Name ?? id;
        Color Colour(string id)
        {
            if (!_colours.TryGetValue(id, out var c)) _colours[id] = c = s_colours[_colours.Count % s_colours.Length];
            return c;
        }

        bool image = d.ImageWidth > 0 && d.ImageHeight > 0 && string.Equals(d.Mode, "image", StringComparison.OrdinalIgnoreCase);
        var tiles = d.Tiles.Select(t =>
        {
            string? id = t.State == "pending" || string.IsNullOrEmpty(t.WorkerId) ? null : t.WorkerId;
            string words = $"Tile {t.TileId}: " + (id == null ? "waiting" : t.State == "completed" ? $"done by {Name(id)}" : $"with {Name(id)}");
            Rect? at = image ? new Rect((double)t.OffsetX / d.ImageWidth, (double)t.OffsetY / d.ImageHeight, (double)t.Width / d.ImageWidth, (double)t.Height / d.ImageHeight) : null;
            return new MapTile(at, id == null ? null : Colour(id), t.State == "completed", words);
        }).ToList();
        Map = new TileMap(tiles, image ? (double)d.ImageWidth / d.ImageHeight : 2);

        var workers = d.Tiles.Where(t => t.State != "pending" && !string.IsNullOrEmpty(t.WorkerId)).Select(t => t.WorkerId!).Distinct().ToList();
        var legend = workers.Select(id => (Name: Name(id), Colour: Colour(id))).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (!legend.Select(l => (l.Name, (Color?)l.Colour)).SequenceEqual(Legend.Select(l => (l.Name, (l.Brush as ISolidColorBrush)?.Color))))
        {
            Legend.Clear();
            foreach (var (name, colour) in legend) Legend.Add(new WorkerColour(name, new SolidColorBrush(colour)));
        }
        TilesText = tiles.Count == 0 ? "The master has no tiles for this job."
            : $"{d.TilesDone} of {d.TilesTotal} tiles done, {d.TilesInFlight} being rendered (paler), the dark ones are waiting.";
        _mapIsFinal = ClusterJobRow.Over(d.JobState);
    }

    // ── Commands ──────────────────────────────────────────────────────────

    /// <summary>No new tiles for the worker; it finishes those it has.</summary>
    public ReactiveCommand<Unit, Unit> QuiesceCommand { get; }
    public ReactiveCommand<Unit, Unit> ResumeCommand { get; }
    /// <summary>Takes the worker out of the master's list.</summary>
    public ReactiveCommand<Unit, Unit> KillCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseWorkerCommand { get; }
    public ReactiveCommand<Unit, Unit> CloseJobCommand { get; }
}
