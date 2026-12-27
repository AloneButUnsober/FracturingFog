// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;

namespace FracturingFog.UI.Avalonia.ViewModels.Animation;

/// <summary>
/// #1245 — the clock every live animation reads: wall time that stands still while paused.
/// The players (region and parameter animations, scenes, palette cycling, sweeps, Math Plane
/// and User Bulb time) take their time steps from it, so one pause holds them all where they
/// are and a resume goes on from there without a jump. Starting any of them resumes the clock.
/// Used on the UI thread.
/// </summary>
public static class AnimationClock
{
    private static TimeSpan s_lost;
    private static DateTime? s_pausedAt;

    /// <summary>The wall clock; tests set it.</summary>
    public static Func<DateTime> Wall { get; set; } = () => DateTime.UtcNow;

    public static bool IsPaused => s_pausedAt != null;

    /// <summary>Now, less all time spent paused.</summary>
    public static DateTime UtcNow => (s_pausedAt ?? Wall()) - s_lost;

    public static event Action? PausedChanged;

    public static void Pause()
    {
        if (s_pausedAt != null) return;
        s_pausedAt = Wall();
        PausedChanged?.Invoke();
    }

    public static void Resume()
    {
        if (s_pausedAt is not { } at) return;
        s_lost += Wall() - at;
        s_pausedAt = null;
        PausedChanged?.Invoke();
    }

    // Players that run on their own timer, wherever their view model lives (a dialog, the main
    // window, the Control Center): what "stop all" stops. Held only while they run.
    private static readonly List<(object Owner, string Name, Action Stop)> s_running = new();

    /// <summary>Whether a player that reported <see cref="Started"/> is still running.</summary>
    public static bool AnyRunning => s_running.Count > 0;

    /// <summary>A player started: everything runs again, and <see cref="StopAll"/> will call
    /// <paramref name="stop"/> until <see cref="Ended"/>.</summary>
    public static void Started(object owner, string name, Action stop)
    {
        Ended(owner, name);
        s_running.Add((owner, name, stop));
        Resume();
    }

    public static void Ended(object owner, string name)
        => s_running.RemoveAll(r => ReferenceEquals(r.Owner, owner) && r.Name == name);

    /// <summary>Stop every running player. True when there was one.</summary>
    public static bool StopAll()
    {
        var all = s_running.ToArray();
        foreach (var r in all) { Ended(r.Owner, r.Name); r.Stop(); }
        return all.Length > 0;
    }
}

/// <summary>#1245 — a stopwatch on <see cref="AnimationClock"/>.</summary>
public sealed class AnimationStopwatch
{
    private DateTime _start;
    private TimeSpan _elapsed;
    private bool _running;

    public TimeSpan Elapsed => _running ? AnimationClock.UtcNow - _start : _elapsed;
    public void Restart() { _start = AnimationClock.UtcNow; _running = true; }
    public void Stop() { _elapsed = Elapsed; _running = false; }
}
