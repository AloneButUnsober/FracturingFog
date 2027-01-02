// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/MasterConfigViewModel.cs
// The limits of a running cluster master (#2508: a flyout of the Cluster part; before that a window),
// read with cluster.config.get and changed with cluster.config.set. The settings are not asked for again
// while they are open: that would overwrite an edit. Only what was changed is sent, and the master
// answers with what it made of it, since it keeps some values within bounds of its own.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Client;
using FracturingFog.Server.Cluster.Protocol;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class MasterConfigViewModel : ViewModelBase
{
    private readonly Func<Task<IClusterAdmin>> _connect;
    private ClusterConfigDto? _saved;
    private bool _busy;

    public MasterConfigViewModel(Func<Task<IClusterAdmin>> connect)
    {
        _connect = connect;
        LoadCommand = ReactiveCommand.CreateFromTask(LoadAsync);
        ApplyCommand = ReactiveCommand.CreateFromTask(ApplyAsync);
    }

    private int _maxJobs, _keep, _tile, _clientRate, _clientBurst = 1, _workerRate, _workerBurst = 1;

    public int ClusterMaxJobs { get => _maxJobs; set => Edit(ref _maxJobs, value, nameof(ClusterMaxJobs)); }
    public int ClusterArtifactRetentionMinutes { get => _keep; set => Edit(ref _keep, value, nameof(ClusterArtifactRetentionMinutes)); }
    public int ClusterTileTargetPixels { get => _tile; set => Edit(ref _tile, value, nameof(ClusterTileTargetPixels)); }
    public int ClientCallPerMinute { get => _clientRate; set => Edit(ref _clientRate, value, nameof(ClientCallPerMinute)); }
    public int ClientCallBurst { get => _clientBurst; set => Edit(ref _clientBurst, value, nameof(ClientCallBurst)); }
    public int WorkerTileNextPerMinute { get => _workerRate; set => Edit(ref _workerRate, value, nameof(WorkerTileNextPerMinute)); }
    public int WorkerTileNextBurst { get => _workerBurst; set => Edit(ref _workerBurst, value, nameof(WorkerTileNextBurst)); }

    private void Edit(ref int field, int value, string name)
    {
        if (field == value) return;
        field = value;
        this.RaisePropertyChanged(name);
        RaiseChanges();
    }

    // Name on screen, the value here, the value at the master, and what 0 means.
    private IEnumerable<(string Name, int Now, int Was, string Zero, string Unit)> Fields()
    {
        if (_saved is not { } s) yield break;
        yield return ("Jobs at once", ClusterMaxJobs, s.ClusterMaxJobs, "no limit", "");
        yield return ("Keep results for", ClusterArtifactRetentionMinutes, s.ClusterArtifactRetentionMinutes, "always", " min");
        yield return ("Tile size", ClusterTileTargetPixels, s.ClusterTileTargetPixels, "the usual 512 pixels", " pixels");
        yield return ("Client requests", ClientCallPerMinute, s.ClientCallPerMinute, "no limit", " a minute");
        yield return ("Client requests, burst", ClientCallBurst, s.ClientCallBurst, "0", "");
        yield return ("Worker tile requests", WorkerTileNextPerMinute, s.WorkerTileNextPerMinute, "no limit", " a minute");
        yield return ("Worker tile requests, burst", WorkerTileNextBurst, s.WorkerTileNextBurst, "0", "");
    }

    private static string Say(int v, string zero, string unit) => v == 0 ? zero : v.ToString("#,0", CultureInfo.InvariantCulture) + unit;

    /// <summary>What Apply changes, one line each.</summary>
    public IReadOnlyList<string> Changes => Fields().Where(f => f.Now != f.Was).Select(f => $"{f.Name}: {Say(f.Was, f.Zero, f.Unit)} → {Say(f.Now, f.Zero, f.Unit)}").ToList();
    public bool HasChanges => Changes.Count > 0;

    /// <summary>The master's values have been read. Before that there is nothing to edit.</summary>
    public bool IsLoaded => _saved != null;
    public bool CanApply => HasChanges && !_busy;

    private string _message = "", _problem = "";
    public string Message { get => _message; private set { this.RaiseAndSetIfChanged(ref _message, value); this.RaisePropertyChanged(nameof(HasMessage)); } }
    public bool HasMessage => Message.Length > 0;
    public string Problem { get => _problem; private set { this.RaiseAndSetIfChanged(ref _problem, value); this.RaisePropertyChanged(nameof(HasProblem)); } }
    public bool HasProblem => Problem.Length > 0;

    private void RaiseChanges()
    {
        foreach (var n in new[] { nameof(Changes), nameof(HasChanges), nameof(CanApply), nameof(IsLoaded) }) this.RaisePropertyChanged(n);
    }

    public ReactiveCommand<Unit, Unit> LoadCommand { get; }
    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }

    /// <summary>The values belong to another master now.</summary>
    internal void Forget() { _saved = null; Message = ""; Problem = ""; RaiseChanges(); }

    /// <summary>Reads the master's values; edits are dropped.</summary>
    public Task LoadAsync() => AskAsync("Reading the master's settings…", async (c, ct) => { Take(await c.GetClusterConfigAsync(ct).ConfigureAwait(true)); return ""; });

    public async Task ApplyAsync()
    {
        if (!CanApply || _saved is not { } s) return;
        static int? If(int now, int was) => now == was ? null : now;
        await AskAsync("Sending…", async (c, ct) =>
        {
            var asked = Fields().ToDictionary(f => f.Name, f => f.Now);
            Take(await c.SetClusterConfigAsync(
                If(ClusterMaxJobs, s.ClusterMaxJobs), If(ClusterArtifactRetentionMinutes, s.ClusterArtifactRetentionMinutes),
                If(ClusterTileTargetPixels, s.ClusterTileTargetPixels), ct,
                clientCallPerMinute: If(ClientCallPerMinute, s.ClientCallPerMinute), clientCallBurst: If(ClientCallBurst, s.ClientCallBurst),
                workerTileNextPerMinute: If(WorkerTileNextPerMinute, s.WorkerTileNextPerMinute), workerTileNextBurst: If(WorkerTileNextBurst, s.WorkerTileNextBurst)).ConfigureAwait(true));
            var bent = Fields().Where(f => f.Now != asked[f.Name]).Select(f => $"{f.Name} is {Say(f.Now, f.Zero, f.Unit)}").ToList();
            return "The master uses the new settings and keeps them." + (bent.Count > 0 ? $" It stayed within its own bounds: {string.Join(", ", bent)}." : "");
        }).ConfigureAwait(true);
    }

    private async Task AskAsync(string meanwhile, Func<IClusterAdmin, CancellationToken, Task<string>> ask)
    {
        if (_busy) return;
        _busy = true;
        this.RaisePropertyChanged(nameof(CanApply));
        Problem = ""; Message = meanwhile;
        try
        {
            await using var c = await _connect().ConfigureAwait(true);
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            Message = await ask(c, limit.Token).ConfigureAwait(true);
        }
        catch (NoAdminCertificateException ex) { Message = ""; Problem = ex.Message; }
        catch (OperationCanceledException) { Message = ""; Problem = "The master did not answer within 10 seconds."; }
        catch (Exception ex)
        {
            Message = "";
            Problem = "The master could not be asked: " + (ex is FFServerException s ? $"{s.Error.Message} ({s.Error.Code})" : ex.Message);
        }
        finally { _busy = false; RaiseChanges(); }
    }

    private void Take(ClusterConfigDto d)
    {
        _saved = d;
        ClusterMaxJobs = d.ClusterMaxJobs; ClusterArtifactRetentionMinutes = d.ClusterArtifactRetentionMinutes; ClusterTileTargetPixels = d.ClusterTileTargetPixels;
        ClientCallPerMinute = d.ClientCallPerMinute; ClientCallBurst = d.ClientCallBurst;
        WorkerTileNextPerMinute = d.WorkerTileNextPerMinute; WorkerTileNextBurst = d.WorkerTileNextBurst;
        RaiseChanges();
    }
}
