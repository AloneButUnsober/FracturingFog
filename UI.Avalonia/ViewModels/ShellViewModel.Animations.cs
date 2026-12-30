// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1245 — pause / resume and stop for every live animation at once: F8 and Shift+F8 in any window
// (WindowService), and the same two commands in Quick Switch.

using FracturingFog.UI.Avalonia.ViewModels.Animation;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class ShellViewModel
{
    /// <summary>Whether something moves that <see cref="ToggleAnimationsPaused"/> can hold.</summary>
    public bool AnyAnimationRunning =>
        AnimationClock.AnyRunning
        || AnimationBusHost.Bus?.IsAnimating == true
        || AnimationBusHost.IsLookAheadPlaying
        || _sceneTimer != null
        || _slideshow is { IsRunning: true };

    /// <summary>Hold every animation where it is, or let all of them go on.</summary>
    public void ToggleAnimationsPaused()
    {
        if (AnimationClock.IsPaused)
        {
            AnimationClock.Resume();
            Main.SetStatus("Animations go on.");
        }
        else if (AnyAnimationRunning)
        {
            AnimationClock.Pause();
            Main.SetStatus("Animations paused. F8 goes on, Shift+F8 stops them.");
        }
        else Main.SetStatus(_video is { IsRunning: true }
            ? "A video zoom can't be paused. Shift+F8 stops it."
            : "No animation is running.");
    }

    private bool _heldForRegion;   // the pause is a region's (#256), so the next region's animation ends it

    /// <summary>#256 — the opened region's animation is loaded but does not start: F8 starts it.</summary>
    private void HoldForRegion()
    {
        AnimationClock.Pause();
        AnimationBusHost.LookAhead?.SetAnimationLookAheadPaused(true);   // paused already: the clock says nothing
        _heldForRegion = true;
        Main.SetStatus("The animation of this region waits. F8 starts it.");
    }

    /// <summary>End every animation. A region's, a scene's and the Julia animation put the values
    /// they moved back, as their own Stop does.</summary>
    public void StopAnimations()
    {
        bool any = AnimationClock.StopAll();
        bool runs = _video is { IsRunning: true } || _slideshow is { IsRunning: true };
        if (_video is { IsRunning: true }) _video.Stop();
        if (_slideshow is { IsRunning: true }) _slideshow.Stop();
        if (_sceneTimer != null || AnimationBusHost.Bus?.HasDynamic == true || AnimationBusHost.IsLookAheadPlaying)
        {
            any = true;
            if (_sceneTimer != null) StopScene();
            // A slideshow and a video zoom clear their own leg's animation as they end.
            if (!runs)
            {
                AnimationEditor?.OnRegionApplied();   // its Live Preview tick goes off
                AnimationBusHost.StopAndRestore(Main.ViewState.FractalParameters);
            }
        }
        AnimationClock.Resume();   // the next one starts moving
        Main.SetStatus(any || runs ? "Animations stopped." : "No animation is running.");
    }

    private void OnAnimationsPausedChanged()
    {
        bool paused = AnimationClock.IsPaused;
        if (!paused) _heldForRegion = false;
        AnimationBusHost.LookAhead?.SetAnimationLookAheadPaused(paused);
        if (_slideshow is { IsRunning: true } s && s.IsPaused != paused)
        {
            s.TogglePause();
            SlideshowVcr.SetPaused(paused);
        }
        RebuildWindowTitle();
    }
}
