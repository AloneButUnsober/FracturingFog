// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using global::Avalonia.Threading;
using FracturingFog.Abstractions.Animation;

namespace FracturingFog.UI.Avalonia.ViewModels.Animation;

/// <summary>
/// Drives any number of <see cref="IParameterAnimator"/> instances on a
/// single 50 ms <see cref="DispatcherTimer"/> at <see cref="DispatcherPriority.Background"/>.
/// Ticks are gated on render-completion: while a render is in flight, the
/// bus skips its tick entirely so motion tracks render cadence rather than
/// the wall clock. Once a tick fires, every enabled animator is integrated
/// against the same <c>dt</c>, then a single render-trigger callback is
/// invoked.
/// <para>
/// Extracted from the original Julia-only animation loop in
/// <c>FractalParamsViewModel.cs</c> so further animated parameters can be
/// added without each one racing the renderer independently. Behaviour is
/// preserved bit-for-bit when only the Julia animator is registered.
/// </para>
/// </summary>
public sealed class ParameterAnimationBus
{
    private readonly DispatcherTimer _timer;
    // Animators split by lifecycle. Permanent = long-lived (Julia animator
    // owned by the FractalParams dialog VM, lifetime tied to that VM).
    // Dynamic = region-attached animations swapped on every JumpToRegion;
    // ClearDynamic wipes them before each new region's set is installed
    // without touching the permanent set.
    private readonly List<IParameterAnimator> _permanent = new();
    private readonly List<IParameterAnimator> _dynamic = new();
    // Scratch buffers reused each tick so ceiling enforcement allocates
    // nothing on the hot path.
    private readonly List<IParameterAnimator> _tickBuffer = new();
    private readonly List<AnimatableParamCost> _costBuffer = new();
    private readonly Action _fire;
    private DateTime _lastTick;
    private bool _renderInFlight;

    /// <summary>Max number of animators ticked per frame. &lt;= 0 = unlimited
    /// (the default). When the enabled count exceeds this, the most expensive
    /// animators are dropped for the frame per
    /// <see cref="AnimatedParamCeilingPolicy.SelectActive"/> — keeps playback
    /// smooth on weak hardware. Animator <c>IsEnabled</c> state is untouched;
    /// dropped animators simply don't integrate this frame.</summary>
    public int Ceiling { get; set; }

    public ParameterAnimationBus(Action fire)
    {
        _fire = fire ?? throw new ArgumentNullException(nameof(fire));
        _timer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(50),
            DispatcherPriority.Background,
            OnTick);
    }

    /// <summary>Add a long-lived animator. Caller owns its lifecycle and
    /// must call <see cref="UnregisterPermanent"/> when done.</summary>
    public void Register(IParameterAnimator animator)
    {
        ArgumentNullException.ThrowIfNull(animator);
        _permanent.Add(animator);
    }

    /// <summary>Remove a previously-registered permanent animator. No-op
    /// if not present.</summary>
    public void UnregisterPermanent(IParameterAnimator animator)
    {
        if (animator == null) return;
        _permanent.Remove(animator);
    }

    /// <summary>Add a dynamic (region-scoped) animator. Wiped by
    /// <see cref="ClearDynamic"/> on each region jump.</summary>
    public void RegisterDynamic(IParameterAnimator animator)
    {
        ArgumentNullException.ThrowIfNull(animator);
        _dynamic.Add(animator);
    }

    /// <summary>Drop every dynamic animator. Call before installing a new
    /// region's animation set so the old set doesn't keep ticking against
    /// stale params.</summary>
    public void ClearDynamic() => _dynamic.Clear();

    /// <summary>#1245 — whether a region / shot animation is loaded.</summary>
    public bool HasDynamic => _dynamic.Count > 0;

    /// <summary>#2078 — advance every enabled dynamic animator by
    /// <paramref name="seconds"/> in one step, outside the timer (no ceiling, no
    /// render). Starts a scene shot part-way through: its camera, param animation
    /// and global tracks jump to that point and then play on from there.</summary>
    public void AdvanceDynamic(double seconds)
    {
        if (!(seconds > 0) || !double.IsFinite(seconds)) return;
        foreach (var a in _dynamic.ToArray())
            if (a.IsEnabled) a.Tick(seconds);
    }

    /// <summary>Host calls this after each render frame completes. Releases
    /// the gate so the next bus tick can fire.</summary>
    public void NotifyRenderCompleted() => _renderInFlight = false;

    /// <summary>Re-evaluate whether the timer should be running based on any
    /// registered animator being enabled. Idempotent — safe to call after
    /// toggling animators on/off.</summary>
    public void Refresh()
    {
        bool anyEnabled = false;
        foreach (var a in _permanent)
        {
            if (a.IsEnabled) { anyEnabled = true; break; }
        }
        if (!anyEnabled)
        {
            foreach (var a in _dynamic)
            {
                if (a.IsEnabled) { anyEnabled = true; break; }
            }
        }

        if (anyEnabled && !_timer.IsEnabled)
        {
            _lastTick = AnimationClock.UtcNow;
            _renderInFlight = false;
            _timer.Start();
        }
        else if (!anyEnabled && _timer.IsEnabled)
        {
            _timer.Stop();
            _renderInFlight = false;
        }
    }

    /// <summary>#987 — true while the timer is running with at least one
    /// enabled animator, i.e. the bus is actively producing render frames.
    /// The slideshow uses it to decide whether a theme change can ride the
    /// animation's own frames as a live palette fade.</summary>
    public bool IsAnimating
    {
        get
        {
            if (!_timer.IsEnabled) return false;
            foreach (var a in _permanent) if (a.IsEnabled) return true;
            foreach (var a in _dynamic) if (a.IsEnabled) return true;
            return false;
        }
    }

    /// <summary>Stop the bus unconditionally. Animator IsEnabled state is
    /// not mutated — caller is responsible for that.</summary>
    public void Stop()
    {
        _timer.Stop();
        _renderInFlight = false;
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_renderInFlight) return;

        var now = AnimationClock.UtcNow;   // #1245 — no step while paused
        double dt = (now - _lastTick).TotalSeconds;
        _lastTick = now;
        if (dt <= 0) return;
        if (dt > 0.1) dt = 0.1;

        // Gather enabled animators in declaration order (permanent first, so
        // the long-lived Julia animator is never the one starved by the
        // ceiling), then let the policy decide which survive the frame.
        _tickBuffer.Clear();
        _costBuffer.Clear();
        foreach (var a in _permanent)
            if (a.IsEnabled) { _tickBuffer.Add(a); _costBuffer.Add(a.Cost); }
        foreach (var a in _dynamic)
            if (a.IsEnabled) { _tickBuffer.Add(a); _costBuffer.Add(a.Cost); }

        if (_tickBuffer.Count == 0) return;

        if (Ceiling > 0 && _tickBuffer.Count > Ceiling)
        {
            var keep = AnimatedParamCeilingPolicy.SelectActive(_costBuffer, Ceiling);
            for (int i = 0; i < _tickBuffer.Count; i++)
                if (keep[i]) _tickBuffer[i].Tick(dt);
        }
        else
        {
            for (int i = 0; i < _tickBuffer.Count; i++) _tickBuffer[i].Tick(dt);
        }

        _renderInFlight = true;
        _fire();
    }
}
