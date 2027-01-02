// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/PolledViewModel.cs
// #2508 — a view model that asks a server again and again while it is on screen (ctl:Live.Source), unless
// the user pauses it. One question at a time: a slow answer does not pile further questions up.

using System;
using System.Reactive;
using System.Threading.Tasks;

using Avalonia.Threading;

using FracturingFog.UI.Avalonia.Controls;

using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public abstract class PolledViewModel : ViewModelBase, ILiveSource, IDisposable
{
    private readonly DispatcherTimer _timer;
    private int _watchers;
    private bool _asking, _again, _paused, _disposed;

    protected PolledViewModel()
    {
        // Every question opens a new mutual-TLS connection (50-100 ms of the server's CPU), so not every second.
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += async (_, _) => await PollOnceAsync();
        RefreshCommand = ReactiveCommand.CreateFromTask(PollOnceAsync);
    }

    /// <summary>Asks now.</summary>
    public ReactiveCommand<Unit, Unit> RefreshCommand { get; }

    /// <summary>The user stopped the refreshing.</summary>
    public bool IsPaused
    {
        get => _paused;
        set
        {
            if (_paused == value) return;
            this.RaiseAndSetIfChanged(ref _paused, value);
            Run();
        }
    }

    /// <summary>Time to the next question.</summary>
    protected virtual int Seconds => 5;

    /// <summary>The words beside the pause button.</summary>
    public string RefreshText => IsPaused ? "paused" : $"refreshes every {Seconds} s";

    internal bool IsWatched => _watchers > 0;
    internal bool IsRunning => _timer.IsEnabled;

    /// <summary>At least that many show it.</summary>
    protected bool IsWatchedBy(int count) => _watchers >= count;

    public void Watch()
    {
        _watchers++;
        if (_watchers == 1) { Run(); return; }
        // Another one may want it more often than those before.
        int before = (int)_timer.Interval.TotalSeconds;
        Pace();
        if (IsRunning && Seconds < before) _ = PollOnceAsync();
    }

    public void Unwatch() { _watchers = Math.Max(0, _watchers - 1); if (_watchers == 0) Run(); else Pace(); }

    private void Run()
    {
        bool on = IsWatched && !IsPaused && !_disposed;
        if (on && !_timer.IsEnabled) { Pace(); _timer.Start(); _ = PollOnceAsync(); }
        else if (!on) _timer.Stop();
        this.RaisePropertyChanged(nameof(RefreshText));
    }

    private void Pace()
    {
        var every = TimeSpan.FromSeconds(Seconds);
        if (_timer.Interval != every) _timer.Interval = every;
        this.RaisePropertyChanged(nameof(RefreshText));
    }

    /// <summary>Asks once. A call while an answer is still awaited is answered by one more question after it.</summary>
    public async Task PollOnceAsync()
    {
        if (_asking) { _again = true; return; }
        _asking = true;
        try
        {
            do { _again = false; await AskAsync().ConfigureAwait(true); } while (_again && !_disposed);
        }
        finally { _asking = false; }
        Pace();
    }

    /// <summary>The question. It keeps its own errors.</summary>
    protected abstract Task AskAsync();

    public void Dispose() { _disposed = true; _timer.Stop(); }
}
