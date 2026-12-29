// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Services/WorkspaceService.cs
//
// Workspace capture/restore (#433, slice 3/3 — #471). Snapshots the current
// window arrangement into a WorkspaceLayout (slice 1 model) and applies a saved
// one back onto the live windows (via the slice 2 WindowService registry).
//
// Ordering is the crux of restore: the render-window MODE (Standard/Mini/Toy/
// Span) is applied FIRST, because Mini/Toy/Span mutate MainWindow geometry and
// stash the prior geometry (MainWindow.axaml.cs _preMini*/_preToy*). Applying
// geometry before the mode settles would fight that stash — so geometry is
// applied on a deferred UI-thread post, after the mode transition. Satellites
// restore last.
//
// Monitor handling: Avalonia Position is virtual-desktop absolute, so replaying
// the saved absolute Position reproduces the monitor placement when the display
// layout is unchanged. WindowService.EnsureOnScreen is the net for when a saved
// monitor is gone — it nudges an off-screen window back onto a real screen.

using System;
using System.Collections.Generic;
using System.Linq;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Services
{
    /// <summary>Captures and restores the live window arrangement as a
    /// <see cref="WorkspaceLayout"/>. UI-thread only.</summary>
    public static class WorkspaceService
    {
        // ── Capture ──────────────────────────────────────────────────────────

        /// <summary>Snapshot the current arrangement into a named workspace.</summary>
        public static WorkspaceLayout Capture(string name, ShellViewModel shell)
        {
            var layout = new WorkspaceLayout { Name = name ?? string.Empty };

            // Global UI scale (#809 / S5 #814) — a whole-UI property, captured on
            // the layout itself.
            layout.UiScale = UiScaleService.Scale;

            var rw = layout.RenderWindow;
            rw.Shape = CurrentShape(shell);
            rw.ResolutionName = shell.FloatingMenu.SelectedResolution;
            rw.Topmost = shell.IsRenderTopmost;
            rw.ToolbarVisible = shell.IsToolbarVisible;
            rw.StatusBarVisible = shell.IsStatusBarVisible;
            rw.FractalType = shell.Main.ViewState.FractalType.ToString();
            rw.PromotedFractalName = shell.Main.SelectedFractalEntry?.Promoted?.Name;

            var main = WindowService.ActiveMainWindow;
            if (main != null)
            {
                // #2467 — put away while an editor has the render: save where it belongs.
                var (state, position, size) = RenderStage.Of(main)?.Placement ?? (main.WindowState, main.Position, main.Bounds.Size);
                rw.DisplayState = ToDisplayState(state);
                rw.X = position.X;
                rw.Y = position.Y;
                rw.Width = (int)Math.Round(size.Width);
                rw.Height = (int)Math.Round(size.Height);
                rw.Monitor = WindowService.CaptureMonitor(main);
            }

            foreach (var (role, win) in WindowService.RegisteredWindows())
            {
                if (role == WindowRole.RenderWindow) continue;
                // #2066: where the panel was inside (section + scroll).
                var panel = win.GetVisualDescendants().OfType<IWorkspacePanelState>().FirstOrDefault();
                layout.Satellites.Add(new SatelliteWindowState
                {
                    PanelSection = panel?.PanelSection,
                    PanelScroll = panel?.PanelScroll,
                    Role = role,
                    CardKey = role == WindowRole.DetachedCard ? WindowService.CardKeyOf(win) : null,   // #2111
                    Visible = win.IsVisible,
                    DisplayState = ToDisplayState(win.WindowState),
                    X = win.Position.X,
                    Y = win.Position.Y,
                    Width = (int)Math.Round(win.Bounds.Width),
                    Height = (int)Math.Round(win.Bounds.Height - WindowService.TitleBarHeightOf(win)),
                    Monitor = WindowService.CaptureMonitor(win),
                });
            }

            return layout;
        }

        // ── Restore ──────────────────────────────────────────────────────────

        /// <summary>Apply a saved workspace onto the live windows. Mode first,
        /// then geometry (deferred), then satellites (deferred). Safe to call with
        /// a null/empty layout (no-op).</summary>
        public static void Restore(WorkspaceLayout? layout, ShellViewModel shell)
        {
            if (layout?.RenderWindow == null) return;
            var rw = layout.RenderWindow;

            // 0. UI scale FIRST — set it before any window is reopened/placed so a
            //    reopened satellite/dialog sizes to the restored scale, and its
            //    saved pixel Width/Height (captured at that same scale) line up.
            //    Back-compat: an older workspace with no captured scale (0) leaves
            //    the current scale untouched rather than forcing 100% (mirrors the
            //    ApplyFractalType behaviour). The render window is unscaled, so this
            //    does not interact with the mode/geometry steps below.
            if (layout.UiScale > 0) UiScaleService.Set(layout.UiScale);

            // 1. Mode FIRST — this may mutate MainWindow geometry (Mini/Toy/Span).
            ApplyShape(shell, rw.Shape);

            // 2. Always-on-top is a plain flag flip (MainWindow mirrors it onto
            //    Window.Topmost).
            shell.IsRenderTopmost = rw.Topmost;

            // 2b. Fractal type — apply before satellites so a type-specific tool
            //     window (e.g. User Equation params) renders on reopen.
            ApplyFractalType(shell, rw);

            // 3. Geometry after the mode transition settles.
            Dispatcher.UIThread.Post(
                () => ApplyRenderGeometry(shell, rw),
                DispatcherPriority.Background);

            // 4. Satellites last, after the render window has taken its shape.
            Dispatcher.UIThread.Post(
                () => RestoreSatellites(layout, shell),
                DispatcherPriority.Background);
        }

        private static void ApplyRenderGeometry(ShellViewModel shell, RenderWindowState rw)
        {
            var main = WindowService.ActiveMainWindow;
            if (main == null) return;

            // Mini/Toy/Span own their own geometry AND their own toolbar/status
            // visibility — the mode set them. Only a Standard window takes the
            // saved position/size/state/chrome; touching a borderless-fullscreen
            // (Span) or compact (Mini/Toy) window here would undo the mode.
            if (rw.Shape != RenderWindowShape.Standard) return;

            // Chrome visibility is part of the captured arrangement.
            shell.IsToolbarVisible = rw.ToolbarVisible;
            shell.IsStatusBarVisible = rw.StatusBarVisible;

            try
            {
                main.WindowState = ToWindowState(rw.DisplayState);

                if (rw.X != 0 || rw.Y != 0)
                    main.Position = new PixelPoint(rw.X, rw.Y);

                if (main.WindowState == WindowState.Normal)
                {
                    // Restore the resolution combo's SELECTION for display. This
                    // queues an async resize to the preset (bootstrap's
                    // ResolutionChanged handler posts it at Normal priority).
                    if (!string.IsNullOrEmpty(rw.ResolutionName))
                        shell.FloatingMenu.SelectedResolution = rw.ResolutionName;

                    // The captured Width/Height are the AUTHORITATIVE size — they
                    // reflect a manual resize, which differs from any preset. Apply
                    // them in a lower-priority (Background) post so they run AFTER
                    // the preset resize above and win, instead of being clobbered by
                    // it (the "manual resize not saved" bug: restore used to prefer
                    // the preset and drop the real size).
                    if (rw.Width > 0 && rw.Height > 0)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            try
                            {
                                main.Width = rw.Width;
                                main.Height = rw.Height;
                                WindowService.EnsureOnScreen(main);
                            }
                            catch { }
                        }, DispatcherPriority.Background);
                    }
                }

                WindowService.EnsureOnScreen(main);
            }
            catch { /* best-effort — a bad saved geometry must not crash restore */ }
        }

        // Bounded retries for placing a reopened satellite. Openers reopen a
        // closed window via Dispatcher.Post (async), so the window often does not
        // exist yet on the first placement attempt — retry until it appears.
        private const int SatellitePlaceAttempts = 15;

        private static void RestoreSatellites(WorkspaceLayout layout, ShellViewModel shell)
        {
            // Reconcile EVERY satellite role, not just the ones in this layout —
            // otherwise recalling workspace B leaves windows that workspace A
            // opened still on screen (the "jumble" when switching workspaces).
            // A role present + visible → open/place; anything else → hide.
            var byRole = new Dictionary<WindowRole, SatelliteWindowState>();
            foreach (var s in layout.Satellites)
                if (s.Role != WindowRole.DetachedCard) byRole[s.Role] = s;

            foreach (WindowRole role in Enum.GetValues(typeof(WindowRole)))
            {
                if (role is WindowRole.RenderWindow or WindowRole.DetachedCard) continue;

                if (byRole.TryGetValue(role, out var s) && s.Visible)
                {
                    // Ensure open (reopens via the slice-2 opener when closed), then
                    // place once the window actually exists and is shown.
                    WindowService.Open(role);
                    PlaceWhenReady(s, SatellitePlaceAttempts);
                }
                else
                {
                    HideSatellite(role, shell);
                }
            }
            RestoreCards(layout, shell);
        }

        // #2111 — the detached cards: close those this workspace does not have, open the rest.
        private static void RestoreCards(WorkspaceLayout layout, ShellViewModel shell)
        {
            var wanted = layout.Satellites.Where(s => s.Role == WindowRole.DetachedCard && s.Visible && !string.IsNullOrEmpty(s.CardKey)).ToList();
            foreach (var (role, win) in WindowService.RegisteredWindows())
                if (role == WindowRole.DetachedCard && !wanted.Any(s => s.CardKey == WindowService.CardKeyOf(win)))
                    try { win.Close(); } catch { }
            foreach (var s in wanted)
                try { if (ControlCenterCards.Open(s.CardKey!, shell.EnsureControlCenter())) PlaceWhenReady(s, SatellitePlaceAttempts); }
                catch { }
        }

        private static Window? WindowOf(SatelliteWindowState s)
            => s.Role == WindowRole.DetachedCard ? (s.CardKey == null ? null : WindowService.FindCard(s.CardKey)) : WindowService.Find(s.Role);

        // Close/hide a satellite the target workspace does not want open.
        //
        // Flag-backed windows (MiniMap/MiniDepth/PostFxHud/ColorTheme) route through
        // their shell visibility flag so the shell's own Sync* path Hides them and
        // the flag stays consistent — and their re-open (flag = true) re-shows the
        // same hidden instance correctly.
        //
        // The bootstrap-owned singletons (UserEquation/Sandbox/UserBulb/Relief3D/
        // LightingFx/AsciiFx) must be CLOSED, not hidden. Their openers key off a
        // static s_*Win singleton: a hidden-but-non-null window makes the opener
        // Activate() a hidden window (never re-shows) or, for LightingFx, toggle it
        // shut — the "needs two Recall clicks" / "form never displays" bugs. Closing
        // nulls the singleton (via each window's Closed handler) so the next Open
        // creates a fresh, visible window.
        private static void HideSatellite(WindowRole role, ShellViewModel shell)
        {
            switch (role)
            {
                case WindowRole.MiniMap:          shell.IsMiniMapVisible = false; return;
                case WindowRole.MiniDepth:        shell.IsMiniDepthVisible = false; return;
                case WindowRole.PostFxHud:        shell.IsPostFxHudVisible = false; return;
                case WindowRole.BilliardRayInset: shell.IsBilliardRayInsetVisible = false; return;
                case WindowRole.ColorThemeEditor: shell.IsColorThemeEditorVisible = false; return;
                case WindowRole.SceneEditor:      shell.IsSceneEditorVisible = false; return;
                case WindowRole.AnimationEditor:  shell.IsAnimationEditorVisible = false; return;
                case WindowRole.MathStudio:       shell.IsMathStudioVisible = false; return;   // #2087
                case WindowRole.MathStudio3D:     shell.IsMathStudio3DVisible = false; return;   // #2088
                case WindowRole.PhysicsLab:       shell.IsPhysicsLabVisible = false; return;     // #2256
                case WindowRole.HelpCentre:       shell.IsHelpVisible = false; return;           // #2093
                case WindowRole.StatusPanel:      shell.IsStatusPanelVisible = false; return;
                case WindowRole.ToolbarPanel:     shell.IsToolbarPanelVisible = false; return;
                default:
                    var win = WindowService.Find(role);
                    if (win != null)
                    {
                        try { win.Close(); } catch { }
                    }
                    return;
            }
        }

        // How many extra times to re-assert a satellite's geometry after it first
        // becomes visible. A freshly-shown window can re-run its CenterOwner
        // startup placement a tick or two after IsVisible flips true, which would
        // otherwise clobber our position; re-asserting overrides that.
        private const int SatelliteReasserts = 3;

        // Applies a satellite's geometry once its window is live + visible. When
        // the opener is still creating the window (async), re-posts up to
        // <paramref name="attemptsLeft"/> times so a reopened Lighting/FX or
        // Color-Theme editor lands where it was saved instead of at its default
        // CenterOwner placement.
        private static void PlaceWhenReady(SatelliteWindowState s, int attemptsLeft)
        {
            Dispatcher.UIThread.Post(() =>
            {
                var win = WindowOf(s);
                if (win == null || !win.IsVisible)
                {
                    if (attemptsLeft > 0) PlaceWhenReady(s, attemptsLeft - 1);
                    return;
                }
                ApplyGeometry(win, s);
                Reassert(s, SatelliteReasserts);
                RestorePanelState(win, s);
            }, DispatcherPriority.Background);
        }

        // Re-apply the saved geometry on the next few UI ticks to beat any late
        // CenterOwner re-centering the window performs after becoming visible.
        private static void Reassert(SatelliteWindowState s, int left)
        {
            if (left <= 0) return;
            Dispatcher.UIThread.Post(() =>
            {
                var win = WindowOf(s);
                if (win is { IsVisible: true }) ApplyGeometry(win, s);
                Reassert(s, left - 1);
            }, DispatcherPriority.Background);
        }

        // #2066: reopen the panel on its saved section and scroll position.
        private static void RestorePanelState(Window win, SatelliteWindowState s)
        {
            if (s.PanelSection == null && s.PanelScroll == null) return;
            Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    var panel = win.GetVisualDescendants().OfType<IWorkspacePanelState>().FirstOrDefault();
                    panel?.RestorePanel(s.PanelSection, s.PanelScroll ?? 0);
                }
                catch { }
            }, DispatcherPriority.Background);
        }

        private static void ApplyGeometry(Window win, SatelliteWindowState s)
        {
            try
            {
                // Manual disables the window's CenterOwner startup placement, which
                // otherwise re-centers over the render window and clobbers X/Y.
                win.WindowStartupLocation = WindowStartupLocation.Manual;
                if (s.CardKey != null) win.SizeToContent = SizeToContent.Manual;   // a card opens as tall as it needs
                if (s.Width > 0) win.Width = s.Width;
                if (s.Height > 0) win.Height = s.Height + WindowService.TitleBarHeightOf(win);
                if (s.X != 0 || s.Y != 0)
                    win.Position = new PixelPoint(s.X, s.Y);
                WindowService.EnsureOnScreen(win);
            }
            catch { }
        }

        // ── Fractal type ─────────────────────────────────────────────────────

        // Re-select the saved fractal type in the toolbar/Control-Center Type combo
        // (Main.SelectedFractalEntry setter applies the type + triggers a render).
        // Back-compat: a workspace with no captured type leaves the current type
        // untouched. A promoted user-equation entry is matched by name first, then
        // any entry of the base type.
        private static void ApplyFractalType(ShellViewModel shell, RenderWindowState rw)
        {
            if (string.IsNullOrWhiteSpace(rw.FractalType)) return;

            var entries = shell.Main.FractalEntries;

            FractalTypeEntry? match = null;
            if (!string.IsNullOrWhiteSpace(rw.PromotedFractalName))
                match = entries.FirstOrDefault(e =>
                    !e.IsDivider && e.Promoted != null &&
                    string.Equals(e.Promoted.Name, rw.PromotedFractalName, StringComparison.OrdinalIgnoreCase));

            if (match == null && FractalTypeNames.TryParse(rw.FractalType, out var ft))
                match = entries.FirstOrDefault(e => !e.IsDivider && e.Promoted == null && e.Type == ft)
                     ?? entries.FirstOrDefault(e => !e.IsDivider && e.Type == ft);

            if (match != null) shell.Main.SelectedFractalEntry = match;
        }

        // ── Mode helpers ─────────────────────────────────────────────────────

        private static RenderWindowShape CurrentShape(ShellViewModel shell)
        {
            if (shell.IsSpanning) return RenderWindowShape.Span;
            if (shell.IsToyMode) return RenderWindowShape.Toy;
            if (shell.IsMiniMode) return RenderWindowShape.Mini;
            return RenderWindowShape.Standard;
        }

        // Reach the target shape from any current one: clear the modes that are
        // not the target first (each exit restores its own stashed geometry), then
        // enter the target. Mini/Toy are mutually exclusive; Span is independent
        // but we treat all four as one selector here.
        private static void ApplyShape(ShellViewModel shell, RenderWindowShape shape)
        {
            if (shape != RenderWindowShape.Span && shell.IsSpanning)
                shell.SetSpanState(false);
            if (shape != RenderWindowShape.Mini && shell.IsMiniMode)
                shell.IsMiniMode = false;
            if (shape != RenderWindowShape.Toy && shell.IsToyMode)
                shell.IsToyMode = false;

            switch (shape)
            {
                case RenderWindowShape.Span:
                    shell.SetSpanState(true);
                    break;
                case RenderWindowShape.Mini:
                    shell.IsMiniMode = true;
                    break;
                case RenderWindowShape.Toy:
                    shell.IsToyMode = true;
                    break;
                case RenderWindowShape.Standard:
                default:
                    break; // all modes already cleared above
            }
        }

        // ── Enum bridges (UI-neutral model ↔ Avalonia) ───────────────────────

        private static WindowDisplayState ToDisplayState(WindowState s) => s switch
        {
            WindowState.Minimized => WindowDisplayState.Minimized,
            WindowState.Maximized => WindowDisplayState.Maximized,
            WindowState.FullScreen => WindowDisplayState.FullScreen,
            _ => WindowDisplayState.Normal,
        };

        private static WindowState ToWindowState(WindowDisplayState s) => s switch
        {
            WindowDisplayState.Minimized => WindowState.Minimized,
            WindowDisplayState.Maximized => WindowState.Maximized,
            WindowDisplayState.FullScreen => WindowState.FullScreen,
            _ => WindowState.Normal,
        };
    }
}
