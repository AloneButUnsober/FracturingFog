// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/FFClientViewModel.cs
// The Remote section's view model (#2505; was the client dialog's): the live cluster and the saved render
// presets of the former request form. The connections are in FFClientViewModel.Connections.cs; a render on
// the server is composed and run in the Command panel (#2506).

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reactive;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Client;
using FracturingFog.Client.LiveCluster;
using FracturingFog.Models;
using FracturingFog.Server.Protocol;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class FFClientViewModel : ViewModelBase
{
    public ClientConnectionStore Connections { get; private set; }
    public RenderOptionsStore Presets { get; private set; }

    public ObservableCollection<string> PresetNames { get; } = new();

    public bool HasPresets => PresetNames.Count > 0;

    public FFClientViewModel()
    {
        Connections = ClientConnectionStore.LoadOrCreate();
        Presets = RenderOptionsStore.LoadOrCreate();
        foreach (var p in Presets.Presets.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase)) PresetNames.Add(p.Name);
        SelectedPreset = PresetNames.FirstOrDefault();
        InitConnections();
    }

    // ── Live cluster mode (#2200) ─────────────────────────────────────────
    //
    // The selected connection's cluster renders the live view's heavy frames. Session
    // only: it starts off (the master password may be needed to open the connection).

    private LiveClusterService? _live;
    private Func<CancellationToken, Task<ILiveClusterTransport>>? _liveConnect;

    /// <summary>Live cluster mode is built into this program (the Windows build wires the
    /// tile engine); false: the block says it is unavailable.</summary>
    public bool LiveClusterAvailable => LiveClusterService.Current != null;

    private bool _liveClusterEnabled;
    public bool LiveClusterEnabled
    {
        get => _liveClusterEnabled;
        set
        {
            if (_liveClusterEnabled == value) return;
            this.RaiseAndSetIfChanged(ref _liveClusterEnabled, value);
            ApplyLiveCluster(reconnect: true);
        }
    }

    private int _liveClusterThresholdMs = LiveClusterSettings.DefaultThresholdMs;
    public int LiveClusterThresholdMs
    {
        get => _liveClusterThresholdMs;
        set
        {
            int v = Math.Clamp(value, LiveClusterSettings.MinThresholdMs, LiveClusterSettings.MaxThresholdMs);
            if (_liveClusterThresholdMs == v) return;
            this.RaiseAndSetIfChanged(ref _liveClusterThresholdMs, v);
            if (LiveClusterEnabled) ApplyLiveCluster(reconnect: false);
        }
    }

    public int LiveClusterMinThresholdMs => LiveClusterSettings.MinThresholdMs;
    public int LiveClusterMaxThresholdMs => LiveClusterSettings.MaxThresholdMs;

    private string _liveClusterStatus = "";
    public string LiveClusterStatus { get => _liveClusterStatus; set => this.RaiseAndSetIfChanged(ref _liveClusterStatus, value); }

    private void ApplyLiveCluster(bool reconnect)
    {
        var live = LiveClusterService.Current;
        if (live == null)
        {
            LiveClusterStatus = "Live cluster mode is not available in this build.";
            return;
        }
        if (!ReferenceEquals(live, _live))
        {
            if (_live != null) _live.StatusChanged -= OnLiveStatus;
            _live = live;
            live.StatusChanged += OnLiveStatus;
        }
        if (!LiveClusterEnabled)
        {
            _liveConnect = null;
            live.Configure(new LiveClusterSettings(false), null);
            return;
        }
        if (reconnect || _liveConnect == null)
        {
            var opts = ResolveConnection(out string error);
            if (opts == null)
            {
                _liveConnect = null;
                live.Configure(new LiveClusterSettings(false), null);
                LiveClusterStatus = "Live cluster: " + error;
                return;
            }
            _liveConnect = ct => ConnectionLiveTransport.ConnectAsync(opts, ct);
        }
        live.Configure(new LiveClusterSettings(true, LiveClusterThresholdMs), _liveConnect);
    }

    private void OnLiveStatus(object? sender, string text)
        => global::Avalonia.Threading.Dispatcher.UIThread.Post(() => LiveClusterStatus = text);

    // ── Saved render presets (#2506) ──────────────────────────────────────

    private string? _selectedPreset;
    /// <summary>A preset the former request form saved; the Command panel opens it as ordinary options.</summary>
    public string? SelectedPreset { get => _selectedPreset; set => this.RaiseAndSetIfChanged(ref _selectedPreset, value); }

    /// <summary>The chosen preset as batch arguments, and what there is no option for.</summary>
    public IReadOnlyList<string>? PresetArgs(out IReadOnlyList<string> lost)
    {
        lost = [];
        return SelectedPreset is { } name && Presets.FindByName(name) is { } preset
            ? RenderPresetArgs.From(preset, n => UserWatermarkStore.Instance.GetByName(n) != null, out lost) : null;
    }
}
