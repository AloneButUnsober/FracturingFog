// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2479: Esc in a pinned picker puts back the picture from before browsing. A region changes much more than
// the place: the type's parameters, lighting, theme, animation, audio drive, palette cycling. All of it is
// remembered here before the first entry is shown.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

using FracturingFog.Audio;
using FracturingFog.Models;
using FracturingFog.Pickers;
using FracturingFog.Rendering.Lighting;
using FracturingFog.UI.Avalonia.ViewModels.Animation;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed partial class ShellViewModel
{
    /// <summary>The undo of one picker.</summary>
    internal IBrowseUndo NewBrowseUndo() => new LookUndo(this);

    private sealed record ThemeBefore(string? Name, LightingFxData Lighting);

    private sealed record ViewBefore(
        NavSnapshot Nav, int PreferredIterations, double Rotation, FractalParameters Parameters,
        FractalTypeEntry? Entry, WatermarkDef? Watermark, bool Cycle, bool Ambient,
        string? Animation, IReadOnlyList<AudioParamBinding>? Audio, NavSnapshot[] History, bool Paused, bool Held);

    private sealed class LookUndo(ShellViewModel shell) : IBrowseUndo
    {
        private ThemeBefore? _theme;
        private ViewBefore? _view;

        public void Before(PickerEntry? entry, string? theme = null)
        {
            // A theme leaves the place alone, and so does putting it back.
            bool view = entry is { Payload: not ThemePick };
            _theme ??= shell.CaptureTheme(theme);
            if (view) _view ??= shell.CaptureView();
        }

        public void Forget()
        {
            if (_view != null) shell.SettleHistory(_view);
            _view = null;
            _theme = null;
        }

        public void Restore()
        {
            var (theme, view) = (_theme, _view);
            _theme = null;
            _view = null;
            if (theme != null) shell.RestoreTheme(theme);
            if (view != null) shell.RestoreView(view, theme?.Name);
        }
    }

    private ThemeBefore CaptureTheme(string? name)
        => new(name ?? (string.IsNullOrEmpty(FloatingMenu.SelectedTheme) ? _themeService.GetActiveThemeName() : FloatingMenu.SelectedTheme),
            Main.ViewState.FractalParameters.Lighting);

    private void RestoreTheme(ThemeBefore t)
    {
        if (!string.IsNullOrEmpty(t.Name))
        {
            _themeService.ApplyTheme(t.Name);
            NameTheme(t.Name);
        }
        Main.ViewState.FractalParameters.Lighting = t.Lighting;
        Main.RenderHost.Trigger();
        RegionApplied?.Invoke(this, EventArgs.Empty);
    }

    private void NameTheme(string name)
    {
        FloatingMenu.SetThemeSilent(name);
        Main.SetThemeName(name);
        _themeGallery?.NotifyCurrentChanged();
    }

    private ViewBefore CaptureView() => new(
        CaptureNavSnapshot(), Main.ViewState.PreferredIterations, Main.ViewState.ViewRotationDeg,
        Copy(Main.ViewState.FractalParameters), Main.SelectedFractalEntry, Main.RegionEmbeddedWatermark,
        Main.PaletteCycleEnabled, Main.AcidFogAmbientEnabled, AnimationBusHost.CurrentAnimationName,
        AudioModulation?.ExportBindings(), _navHistory.ToArray(), AnimationClock.IsPaused, _heldForRegion);

    private void RestoreView(ViewBefore v, string? theme)
    {
        var p = Main.ViewState.FractalParameters;
        var (equation, sandbox, bulb) = (p.UserEquationSource, p.SandboxSource, p.UserBulbSource);
        Put(v.Parameters, p);
        // The calculators compile a formula once and keep it until they are told of another one.
        if (p.UserEquationSource != equation && !string.IsNullOrWhiteSpace(p.UserEquationSource)) Main.RenderHost.CompileUserEquation(p.UserEquationSource);
        if (p.SandboxSource != sandbox && !string.IsNullOrWhiteSpace(p.SandboxSource)) Main.RenderHost.CompileSandbox(p.SandboxSource);
        if (p.UserBulbSource != bulb && !string.IsNullOrWhiteSpace(p.UserBulbSource)) Main.RenderHost.CompileUserBulb(p.UserBulbSource);
        Main.RegionEmbeddedWatermark = v.Watermark;
        Main.AcidFogAmbientEnabled = v.Ambient;
        Main.PaletteCycleEnabled = v.Cycle;
        AnimationBusHost.LoadRegionAnimation(
            string.IsNullOrEmpty(v.Animation) ? null : _themeService.GetAnimation(v.Animation),
            p, AnimationSessionMode.NewSession, allowLookAhead: true);
        if (v.Held) HoldForRegion();
        else if (_heldForRegion && !v.Paused) AnimationClock.Resume();   // held for the region that was only shown
        else if (v.Paused) { _heldForRegion = false; AnimationClock.Pause(); }
        AnimationEditor?.OnRegionApplied();
        ApplyNavSnapshot(v.Nav, v.PreferredIterations, v.Rotation);
        Main.SetFractalEntrySilent(v.Entry);
        AudioModulation?.LoadBindings(v.Audio);
        AudioModulation?.Rebind();
        _navHistory.Clear();
        foreach (var s in v.History) _navHistory.AddLast(s);
        if (!string.IsNullOrEmpty(theme)) NameTheme(theme);   // the list of themes may have followed the type
        RegionApplied?.Invoke(this, EventArgs.Empty);
    }

    // Kept: Backspace goes to the view from before browsing, not through everything that was shown.
    private void SettleHistory(ViewBefore v)
    {
        _navHistory.Clear();
        foreach (var s in v.History) _navHistory.AddLast(s);
        _navLastSettled = v.Nav;
        RecordNavChange();
    }

    private static readonly PropertyInfo[] s_settings = typeof(FractalParameters)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(x => x.CanRead && x.GetSetMethod() != null && x.GetIndexParameters().Length == 0).ToArray();

    // Lists come from Clone, which copies them; everything else from the original, so that a property Clone
    // does not know keeps its value as well.
    internal static FractalParameters Copy(FractalParameters from)
    {
        var to = from.Clone();
        foreach (var x in s_settings)
            if (x.PropertyType.IsValueType || x.PropertyType == typeof(string) || x.GetValue(to) == null) x.SetValue(to, x.GetValue(from));
        return to;
    }

    // In place: editors, animations and the audio drive hold on to the live object.
    internal static void Put(FractalParameters from, FractalParameters live)
    {
        foreach (var x in s_settings) x.SetValue(live, x.GetValue(from));
    }
}
