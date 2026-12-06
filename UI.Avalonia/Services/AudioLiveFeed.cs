// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using Avalonia.Threading;
using FracturingFog.Audio;

namespace FracturingFog.UI.Avalonia.Services;

/// <summary>
/// #2084 — one 20 Hz UI-thread pulse of live audio frames for the binding
/// editors' sparklines and readouts. The host sets <see cref="Source"/> once
/// (the capture driver's modulation source); each visible
/// <c>AudioBindingEditor</c> subscribes while it is on screen, and the timer
/// runs only while someone listens. Sampling is pull-only, so it never touches
/// the render-gated animation bus.
/// </summary>
public static class AudioLiveFeed
{
    private static DispatcherTimer? s_timer;
    private static EventHandler<AudioModulationFrame>? s_frame;
    private static int s_listeners;

    /// <summary>Where frames come from (null = no audio backend: inactive frames).</summary>
    public static Func<IAudioModulationSource?>? Source { get; set; }

    /// <summary>Raised on the UI thread ~20 times a second while subscribed.</summary>
    public static event EventHandler<AudioModulationFrame>? Frame
    {
        add
        {
            s_frame += value;
            if (++s_listeners == 1) Start();
        }
        remove
        {
            s_frame -= value;
            if (--s_listeners <= 0) { s_listeners = 0; Stop(); }
        }
    }

    /// <summary>The current frame (inactive when there is no running source).</summary>
    public static AudioModulationFrame Sample()
    {
        try
        {
            var src = Source?.Invoke();
            return src is { IsActive: true } ? src.Sample() : AudioModulationFrame.Inactive;
        }
        catch
        {
            return AudioModulationFrame.Inactive;
        }
    }

    private static void Start()
    {
        s_timer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background,
            (_, _) => s_frame?.Invoke(null, Sample()));
        s_timer.Start();
    }

    private static void Stop() => s_timer?.Stop();
}
