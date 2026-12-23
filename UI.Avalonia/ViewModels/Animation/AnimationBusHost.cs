// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using FracturingFog.Abstractions.Animation;
using FracturingFog.Audio;
using FracturingFog.Models;
using FracturingFog.Render;

namespace FracturingFog.UI.Avalonia.ViewModels.Animation;

/// <summary>
/// App-scoped owner of a long-lived <see cref="ParameterAnimationBus"/> used
/// for region-attached animations. Lives outside the FractalParams dialog
/// so animations play even when the dialog is closed. Initialised once by
/// the shell at startup with the render-trigger callback; subsequent
/// <see cref="Initialize"/> calls are no-ops.
/// <para>
/// Region recall calls <see cref="LoadRegionAnimation"/> to swap the bus's
/// dynamic animator set. The dialog-owned bus on
/// <c>FractalParamsViewModel</c> continues to own the Julia c orbit
/// independently — they run as two buses with two timers but share the
/// same render host, so a Julia animation toggle from the dialog and a
/// region animation attached on the active region coexist without
/// coordination. Unifying the two buses is Phase 4 work, when slideshow
/// integration makes the single-bus invariant easy to express.
/// </para>
/// </summary>
public static class AnimationBusHost
{
    private static ParameterAnimationBus? _bus;
    private static readonly object _gate = new();
    private static Action? _fire;

    // #962 — pre-animation values of the params the current session drives, so an
    // explicit stop (StopAndRestore) puts the fractal back where it was.
    private static readonly AnimationBaseline s_baseline = new();

    /// <summary>The current session's baseline (read-only view for diagnostics/tests).</summary>
    public static AnimationBaseline Baseline => s_baseline;

    /// <summary>The shared region-animation bus, or null if
    /// <see cref="Initialize"/> hasn't been called yet (e.g. headless test
    /// process before shell startup).</summary>
    public static ParameterAnimationBus? Bus => _bus;

    /// <summary>#998 — name of the region / shot animation currently loaded on
    /// the bus (null when none). The Command panel reports it as a gap: a still
    /// command captures one moment of it.</summary>
    public static string? CurrentAnimationName { get; private set; }

    /// <summary>#2198 — the render host's look-ahead player (set by the shell at startup;
    /// null in a headless process). A region's animation plays from its cache when the
    /// user turned look-ahead on in Application Settings.</summary>
    public static IAnimationLookAhead? LookAhead { get; set; }

    /// <summary>#2198 — why the last region animation did not play from the cache (null
    /// when it did, or look-ahead is off).</summary>
    public static string? LastLookAheadRefusal { get; private set; }

    /// <summary>#2198 — true while a region's animation plays from the look-ahead cache
    /// (the bus is idle then: the host presents the cached frames).</summary>
    public static bool IsLookAheadPlaying => LookAhead?.IsAnimationLookAheadActive == true;

    /// <summary>#2198 — stop cached playback (a slideshow, video or scene takes the screen).
    /// Renders once when it was playing, so the window shows the live parameters again
    /// instead of the last cached frame. Returns whether it was playing.</summary>
    public static bool StopLookAhead()
    {
        if (!IsLookAheadPlaying) return false;
        LookAhead!.StopAnimationLookAhead();
        _fire?.Invoke();
        return true;
    }

    /// <summary>Construct the bus with the supplied render-trigger callback.
    /// Idempotent — subsequent calls return without effect.</summary>
    public static ParameterAnimationBus Initialize(Action fire)
    {
        ArgumentNullException.ThrowIfNull(fire);
        lock (_gate)
        {
            _fire ??= fire;
            _bus ??= new ParameterAnimationBus(fire);
            return _bus;
        }
    }

    /// <summary>Swap the dynamic animator set to the named animation,
    /// bound to <paramref name="target"/> (typically the active
    /// <c>FractalParameters</c>). Pass a null or empty name to clear
    /// without installing a new set. <paramref name="data"/> may be null
    /// when the caller couldn't resolve the name — the bus simply clears.
    /// No-op if the bus isn't initialised yet.</summary>
    public static void LoadRegionAnimation(AnimationData? data, object target)
        => LoadRegionAnimation(data, target, AnimationSessionMode.NewSession);

    /// <summary>#962 — as <see cref="LoadRegionAnimation(AnimationData?, object)"/>, choosing
    /// what happens to the pre-animation baseline:
    /// <see cref="AnimationSessionMode.NewSession"/> (a region / leg / shot was just applied
    /// authoritatively — start over from the current values, never restore the old ones) or
    /// <see cref="AnimationSessionMode.Continue"/> (the same session re-pushed, e.g. the
    /// editor's Live Preview after an edit — keep the original baseline, add new params).</summary>
    public static void LoadRegionAnimation(AnimationData? data, object target, AnimationSessionMode mode)
        => LoadRegionAnimation(data, target, mode, allowLookAhead: false);

    /// <summary>#2198 — as <see cref="LoadRegionAnimation(AnimationData?, object, AnimationSessionMode)"/>;
    /// with <paramref name="allowLookAhead"/> (a user's region recall) and look-ahead on in
    /// the settings, a new session plays from the render host's frame cache instead of the
    /// bus. Any other load (editor preview, scene, slideshow leg) stops cached playback
    /// and plays live.</summary>
    public static void LoadRegionAnimation(AnimationData? data, object target, AnimationSessionMode mode, bool allowLookAhead)
    {
        if (_bus == null) return;
        bool wasCached = LookAhead?.IsAnimationLookAheadActive == true;
        if (wasCached) LookAhead!.StopAnimationLookAhead();
        LastLookAheadRefusal = null;
        CurrentAnimationName = data != null && target != null ? data.Name : null;

        if (target != null)
        {
            if (mode == AnimationSessionMode.NewSession || !ReferenceEquals(s_baseline.Target, target))
                s_baseline.Begin(target);
            s_baseline.Capture(data);
        }

        _bus.ClearDynamic();

        if (data == null || target == null)
        {
            _bus.Refresh();
            if (wasCached) _fire?.Invoke();   // the window still shows a cached frame
            return;
        }

        if (allowLookAhead && mode == AnimationSessionMode.NewSession && TryStartLookAhead(data))
        {
            _bus.Refresh();   // idle: the host plays the cached frames
            return;
        }
        if (wasCached) _fire?.Invoke();

        bool includesRaymarched3D = false;
        foreach (var animator in data.ToAnimators(target))
        {
            _bus.RegisterDynamic(animator);
            if (animator.Cost == AnimatableParamCost.Moderate) includesRaymarched3D = true;
        }

        _bus.Ceiling = ResolveCeiling(includesRaymarched3D);
        _bus.Refresh();
    }

    /// <summary>#962 — explicit stop: drop the dynamic animators and write the session's
    /// pre-animation values back onto <paramref name="target"/> (Animation Editor Live
    /// Preview off / Close, Scene preview stop). No restore when the session belongs to a
    /// different params object. Triggers one render when anything was restored.</summary>
    public static void StopAndRestore(object target)
    {
        CurrentAnimationName = null;
        StopLookAhead();
        if (_bus != null)
        {
            _bus.ClearDynamic();
            _bus.Refresh();
        }
        if (target != null && ReferenceEquals(s_baseline.Target, target))
        {
            if (s_baseline.Restore()) _fire?.Invoke();
        }
    }

    /// <summary>Scene Engine Roadmap Phase S6 — swap the dynamic animator set to
    /// one scene shot: its param-animation (if any) plus its keyframed orbit
    /// camera (if the shot carries a <see cref="SceneShot.Camera"/> and its
    /// fractal type supports one). This is where the S3
    /// <see cref="CameraTrackAnimator"/> — deferred at S3 with "bus registration
    /// is S6" — finally registers on the bus, so scene-camera motion inherits the
    /// same render-completion gate + animated-param ceiling as every other track.
    /// <paramref name="target"/> is the live <see cref="FractalParameters"/> the
    /// shot drives; <paramref name="shotAnimation"/> is the resolved
    /// param-animation asset (null = none). No-op if the bus isn't initialised.
    /// <para><paramref name="globalTracks"/> are the scene's S8 scene-wide
    /// post/look tracks — re-installed on every shot (the bus clears its dynamic
    /// set per cut) seeded at <paramref name="globalTimeOffset"/> (this shot's
    /// global start time) so the sweep continues mid-timeline across a cut instead
    /// of restarting.</para></summary>
    /// <param name="audioTracks">The scene's #265 audio-reactive post/look tracks —
    /// re-installed per shot alongside the keyframe globals. Driven live from
    /// <paramref name="audioSource"/>; skipped when either is null / empty (a
    /// headless or silent backend leaves the base look untouched).</param>
    /// <param name="audioSource">Live audio modulation source for
    /// <paramref name="audioTracks"/>. Null = no audio reactivity this run.</param>
    public static void LoadSceneShot(SceneShot shot, AnimationData? shotAnimation, FractalParameters target,
        IReadOnlyList<SceneGlobalTrack>? globalTracks = null, double globalTimeOffset = 0.0,
        IReadOnlyList<SceneAudioTrack>? audioTracks = null, IAudioModulationSource? audioSource = null,
        FractalType? liveType = null, double viewZoom = 1.0,
        FracturingFog.ViewState.FractalViewState? view = null)
    {
        if (_bus == null) return;
        StopLookAhead();   // #2198 — scenes play live

        // #962 — each shot is applied authoritatively: new session, baseline = the
        // shot's starting values of its param-animation tracks.
        if (target != null)
        {
            s_baseline.Begin(target);
            s_baseline.Capture(shotAnimation);
        }

        _bus.ClearDynamic();

        if (shot == null || target == null)
        {
            _bus.Refresh();
            return;
        }

        bool includesRaymarched3D = false;

        // Param-animation animators (same path as a region-attached animation).
        if (shotAnimation != null)
        {
            foreach (var animator in shotAnimation.ToAnimators(target))
            {
                _bus.RegisterDynamic(animator);
                if (animator.Cost == AnimatableParamCost.Moderate) includesRaymarched3D = true;
            }
        }

        // Keyframed orbit camera (S3) — 3D-camera types, or a Relief 3D shot's
        // oblique camera (#1049). The camera follows the type the live view is
        // actually showing (the shot's region decides it, as in export), so a
        // stale SceneShot.FractalType can't bind the wrong camera.
        var cameraType = liveType ?? shot.FractalType;
        if (shot.Camera != null
            && shot.Camera.Keys.Count > 0
            && CameraParamBinding.Supports(cameraType, target))
        {
            var camera = new CameraTrackAnimator(shot.Camera, target, cameraType)
            {
                Loop = true, // the shot loops its camera across its own window
                ViewZoom = viewZoom, // #2077 — dive / fly-through undo the view's zoom dolly
            };
            _bus.RegisterDynamic(camera);
            includesRaymarched3D = true; // raymarched 3D — drop first under load
        }

        // #2188 — a 2D shot's camera track moves the live view's centre and zoom (the
        // deep-zoom engine takes over past double / OD as the view gets there), and
        // (#2223) its turn, which the live host renders as the export does. The track's
        // opening pose goes on at once, so the shot's first frame is not the region's
        // level view.
        if (view != null && shot.Camera2D is { Keys.Count: > 0 } track2D
            && !FracturingFog.ViewState.FractalViewState.IsThreeD(cameraType))
        {
            try { track2D.Evaluate(0.0).ApplyTo(view); }
            catch (FormatException) { /* an unreadable key: the animator stops on it too */ }
            _bus.RegisterDynamic(new View2DTrackAnimator(track2D, view) { Loop = true });
        }

        // Scene-wide post/look tracks (S8). Cheap (post-process scalars) — the
        // ceiling never sheds them ahead of a raymarch track. Seeded at this
        // shot's global start so global time is continuous across cuts.
        if (globalTracks != null)
        {
            var g = new SceneGlobalTrackAnimator(globalTracks, target, globalTimeOffset);
            if (g.HasWork) _bus.RegisterDynamic(g);
        }

        // Scene-wide audio-reactive tracks (#265). Cheap (post-process scalars),
        // driven live from the modulation source. Needs both tracks and a source —
        // no source (headless / silent) leaves the base look untouched.
        if (audioTracks != null && audioTracks.Count > 0 && audioSource != null)
        {
            var a = new SceneAudioTrackAnimator(audioTracks, target, audioSource);
            if (a.HasWork) _bus.RegisterDynamic(a);
        }

        _bus.Ceiling = ResolveCeiling(includesRaymarched3D);
        _bus.Refresh();
    }

    /// <summary>#2078 — jump the shot just loaded by <see cref="LoadSceneShot"/> to
    /// <paramref name="localSeconds"/> into it (the Scene Editor's playhead): its
    /// camera, param animation and global tracks advance in one step, then play on.</summary>
    public static void AdvanceSceneShot(double localSeconds) => _bus?.AdvanceDynamic(localSeconds);

    /// <summary>#2078 — hold the shot just loaded by <see cref="LoadSceneShot"/> at
    /// <paramref name="localSeconds"/>: advance it there, then drop its animators so
    /// the live view stays on that moment (a paused playhead), and render once.</summary>
    public static void HoldSceneShotAt(double localSeconds)
    {
        if (_bus == null) return;
        StopLookAhead();
        _bus.AdvanceDynamic(localSeconds);
        _bus.ClearDynamic();
        _bus.Refresh();
        _fire?.Invoke();
    }

    /// <summary>#2080 — the Animation Editor's scrub: play <paramref name="data"/> on
    /// <paramref name="target"/> from its start to <paramref name="seconds"/>, then drop
    /// the animators so the live view holds that moment (the editor's Live Preview, when
    /// on, re-pushes the animation afterwards). Keeps the editor session's baseline, so
    /// Stop still restores the values from before the preview.</summary>
    public static void HoldAnimationAt(AnimationData data, object target, double seconds)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(target);
        if (_bus == null) return;
        LoadRegionAnimation(data, target, AnimationSessionMode.Continue);
        // AdvanceDynamic ignores 0: a hair past it still applies the start value.
        HoldSceneShotAt(System.Math.Max(1e-9, double.IsFinite(seconds) ? seconds : 0));
    }

    /// <summary>#2080 — the animated-param ceiling a leg would play under (the user's
    /// override, else the hardware default), for the Animation Editor's frame-cost meter.</summary>
    public static int CeilingFor(bool includesRaymarched3D) => ResolveCeiling(includesRaymarched3D);

    // Cached so we hit disk once, not on every region jump.
    private static int _ceilingOverride = -1;

    /// <summary>Drop the cached ceiling override so the next region jump
    /// re-reads animation-settings.json. Call after the App Settings dialog
    /// saves a new override, otherwise the stale cached value sticks until
    /// process restart.</summary>
    public static void InvalidateCeilingCache()
    {
        _ceilingOverride = -1;
        _settings = null;   // #2198 — the look-ahead settings too
    }

    private static AnimationSettings? _settings;

    /// <summary>#2198 — the saved animation settings (read once, until the next
    /// <see cref="InvalidateCeilingCache"/>). Tests may set them.</summary>
    public static AnimationSettings Settings
    {
        get
        {
            if (_settings == null)
            {
                try { _settings = AnimationSettingsStore.Load(); }
                catch { _settings = new AnimationSettings(); }
            }
            return _settings;
        }
        set => _settings = value;
    }

    private static bool TryStartLookAhead(AnimationData data)
    {
        var s = Settings;
        if (!s.LookAheadEnabled || LookAhead == null) return false;
        if (LookAhead.StartAnimationLookAhead(data, s, out string? why)) return true;
        LastLookAheadRefusal = why;
        return false;
    }

    /// <summary>Resolve the ceiling for the current leg: the user's manual
    /// override if set (&gt; 0), else the hardware-derived default from
    /// <see cref="AnimatedParamCeilingPolicy"/>.</summary>
    private static int ResolveCeiling(bool includesRaymarched3D)
    {
        if (_ceilingOverride < 0)
        {
            try { _ceilingOverride = AnimationSettingsStore.Load().AnimatedParamCeilingOverride; }
            catch { _ceilingOverride = 0; }
        }
        if (_ceilingOverride > 0) return _ceilingOverride;
        return AnimatedParamCeilingPolicy.DefaultCeiling(
            HardwareProfile.Detect(), includesRaymarched3D);
    }
}

/// <summary>#962 — what <see cref="AnimationBusHost.LoadRegionAnimation(AnimationData?, object, AnimationSessionMode)"/>
/// does with the pre-animation baseline.</summary>
public enum AnimationSessionMode
{
    /// <summary>Params were just set authoritatively (region jump, slideshow leg, scene
    /// shot): start a new baseline from the current values; never restore the old one.</summary>
    NewSession,
    /// <summary>Same session re-pushed (editor Live Preview after an edit): keep the
    /// original baseline and add any newly targeted params.</summary>
    Continue,
}
