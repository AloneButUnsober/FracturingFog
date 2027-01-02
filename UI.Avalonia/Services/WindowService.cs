// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Views;

namespace FracturingFog.UI.Avalonia.Services
{
    /// <summary>
    /// Single owner of window opening for the Avalonia shell.
    ///
    /// Before this existed, every dialog self-showed with an ad-hoc mix of
    /// <c>ShowDialog(owner)</c> vs <c>Show()</c>, per-dialog
    /// <c>WindowStartupLocation</c>, scattered <c>Topmost=true</c>, and repeated
    /// <c>Opened += Activate()</c> Win32 nested-modal workarounds — the root
    /// cause of windows opening on-top/under unpredictably and of dialogs
    /// rendering off-screen or clipped on small monitors (nothing clamped a
    /// SizeToContent window to the display).
    ///
    /// Routing every open through here gives one place that resolves the owner,
    /// clamps the window to fit the target screen, applies the foreground fix,
    /// and (optionally) targets a specific monitor.
    /// </summary>
    public static class WindowService
    {
        /// <summary>The desktop lifetime's main window, or null in non-desktop
        /// hosts. Central resolver so call-sites stop re-deriving it.</summary>
        public static Window? ActiveMainWindow =>
            Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desk
                ? desk.MainWindow
                : null;

        /// <summary>What a new window or dialog belongs to: the main window, or while
        /// that is minimised the editor that has the render docked (#2467).</summary>
        public static Window? OwnerWindow
        {
            get { var main = ActiveMainWindow; return RenderStage.Of(main)?.Owner ?? main; }
        }

        /// <summary>#2467 — show a tool window that belongs to the main window. While
        /// an editor has the render, it stays open when the main window is minimised.</summary>
        public static void ShowTool(Window win)
        {
            var main = ActiveMainWindow;
            if (RenderStage.Of(main) is { } stage) stage.Show(win);
            else if (main != null) win.Show(main);
            else win.Show();
        }

        /// <summary>Where a newly opened window should be positioned.</summary>
        public enum Placement
        {
            /// <summary>Centered over the owner (falls back to active screen).</summary>
            CenterOwner,
            /// <summary>Centered on the owner's current screen.</summary>
            CenterScreen,
            /// <summary>Centered on a non-primary monitor if one exists, else the
            /// owner's screen. The primitive behind "auto-populate second
            /// monitor" (the policy toggle itself lands later).</summary>
            SecondaryMonitor,
        }

        // Fraction of the target screen's working area a dialog may occupy.
        // Leaves a margin so title bar + buttons are never pushed off-screen.
        private const double DefaultFitFraction = 0.92;

        /// <summary>
        /// Prepares and shows <paramref name="win"/> as a modal dialog owned by
        /// <paramref name="owner"/> (or the main window when null). Applies the
        /// screen-fit clamp, the foreground-activation fix, and placement.
        /// Fire-and-forget friendly: callers that resolve via <c>Closed</c> can
        /// ignore the returned task. Falls back to a modeless <c>Show()</c> when
        /// no owner is available.
        /// </summary>
        public static Task ShowDialogAsync(
            Window win,
            Window? owner = null,
            Placement placement = Placement.CenterOwner,
            double fitFraction = DefaultFitFraction)
        {
            if (win == null) throw new ArgumentNullException(nameof(win));
            owner ??= OwnerWindow;

            Prepare(win, owner, placement, fitFraction);

            if (owner != null)
                return win.ShowDialog(owner);

            win.Show();
            return Task.CompletedTask;
        }

        /// <summary>
        /// Wraps a feature panel (<c>UserControl</c>) in a <see cref="PanelHostWindow"/>
        /// and shows it modally with the standard placement + screen-fit
        /// treatment. Resolves to the host's <see cref="PanelHostWindow.DialogResult"/>
        /// once closed (true = VM committed, false = cancelled, null = X/Esc).
        /// This is the pop-out path for the Hybrid shell's F3 conversion.
        /// </summary>
        public static Task<bool?> ShowPanelDialogAsync(
            Control panel,
            PanelHostOptions options,
            Window? owner = null,
            Placement placement = Placement.CenterOwner)
        {
            if (panel == null) throw new ArgumentNullException(nameof(panel));
            if (options == null) throw new ArgumentNullException(nameof(options));

            var host = new PanelHostWindow(panel, options);
            var tcs = new TaskCompletionSource<bool?>();
            host.Closed += (_, _) => tcs.TrySetResult(host.DialogResult);
            _ = ShowDialogAsync(host, owner, placement);
            return tcs.Task;
        }

        // ── Standalone Volumetric Lighting & FX window ───────────────────────
        //
        // Single app-wide instance. Every launcher (Fractal Params panel, Relief
        // 3D panel, the shell menu) routes through here so the window is ALWAYS
        // owned by the main render window — never the calling panel. An
        // owned-of-panel VL FX window closed with its owner (Avalonia cascades
        // owned windows shut), which is the "closing the calling form also
        // closed VL FX" bug; owning to the main window makes it truly standalone.
        // The Lighting/FX block is fractal-type-independent, so a single window
        // shared across callers is correct.
        private static PanelHostWindow? s_lightingFx;

        /// <summary>#2111 — the Lighting &amp; FX window is open.</summary>
        public static bool IsLightingFxOpen => s_lightingFx != null;

        /// <summary>#2111 — raised (UI thread) when it opens or closes.</summary>
        public static event Action? LightingFxOpenChanged;

        private static PanelHostOptions LightingFxOptions(string title) =>
            new PanelHostOptions(
                title,
                Width: 1180, Height: 780, MinWidth: 380, MinHeight: 360,   // #2060 inspector: rail + rows (board 6 width); #2066 compact below 560
                SizeToContentHeight: false, CompactWidth: PanelHostWindow.CompactPanel, CanResize: true, ShowInTaskbar: true,
                StartupLocation: WindowStartupLocation.CenterOwner,
                Background: new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28)));

        /// <summary>
        /// Opens the app-wide Volumetric Lighting &amp; FX window (or re-focuses
        /// it, rebinding to <paramref name="dataContext"/>, when already open).
        /// Non-modal and owned by the main window, so closing the launching panel
        /// never closes it. Returns the live window.
        /// </summary>
        public static PanelHostWindow ShowLightingFx(
            object dataContext, string title = "Volumetric Lighting & FX")
        {
            if (s_lightingFx is { IsVisible: true })
            {
                s_lightingFx.DataContext = dataContext;
                try { s_lightingFx.Activate(); } catch { }
                return s_lightingFx;
            }

            var win = new PanelHostWindow(new LightingFxDialog(), LightingFxOptions(title))
            {
                DataContext = dataContext,
            };
            win.Closed += (_, _) =>
            {
                if (ReferenceEquals(s_lightingFx, win)) s_lightingFx = null;
                LightingFxOpenChanged?.Invoke();
            };
            s_lightingFx = win;
            WindowSizeMemory.Attach(win, "lighting-fx");
            RegisterWindow(WindowRole.LightingFx, win);

            var owner = ActiveMainWindow;
            // Prepare() gives the standard screen-fit clamp, foreground fix, and
            // (crucially in Span/Mini/Toy mode) the render-window Topmost match so
            // the panel is not hidden behind the borderless render surface.
            Prepare(win, owner);
            ShowTool(win);
            LightingFxOpenChanged?.Invoke();
            return win;
        }

        /// <summary>
        /// Menu behavior: closes the Lighting &amp; FX window if open, otherwise
        /// opens it via <see cref="ShowLightingFx"/> using a lazily built
        /// DataContext (so the VM is only constructed when actually shown).
        /// </summary>
        public static void ToggleLightingFx(
            Func<object> dataContextFactory, string title = "Volumetric Lighting & FX")
        {
            if (s_lightingFx != null)
            {
                try { s_lightingFx.Close(); } catch { }
                s_lightingFx = null;
                LightingFxOpenChanged?.Invoke();
                return;
            }
            ShowLightingFx(dataContextFactory(), title);
        }

        /// <summary>
        /// Prepares and shows <paramref name="win"/> modelessly (non-modal),
        /// e.g. tool/palette windows and pop-out panels. Same placement +
        /// screen-fit + activation treatment as <see cref="ShowDialogAsync"/>.
        /// </summary>
        public static void Show(
            Window win,
            Window? owner = null,
            Placement placement = Placement.CenterOwner,
            double fitFraction = DefaultFitFraction)
        {
            if (win == null) throw new ArgumentNullException(nameof(win));
            owner ??= OwnerWindow;
            Prepare(win, owner, placement, fitFraction);
            win.Show();
        }

        /// <summary>
        /// Applies the shared window treatment without showing: screen-fit
        /// <c>MaxWidth</c>/<c>MaxHeight</c> clamp, foreground activation on
        /// open, and placement. Public so pop-out hosts (Phase F3/S2) can reuse
        /// it on windows they show themselves.
        /// </summary>
        public static void Prepare(
            Window win,
            Window? owner,
            Placement placement = Placement.CenterOwner,
            double fitFraction = DefaultFitFraction)
        {
            // Global UI-scale wrap (#809 / S2 #811). Done first so the scaled
            // declared Width/Height feed the placement/centering below. No-op for
            // the render window and splash, and idempotent on re-Prepare.
            AttachUiScale(win);

            var screen = ResolveScreen(win, owner, placement);
            ApplyScreenFit(win, screen, fitFraction);
            ApplyPlacement(win, owner, screen, placement);
            MatchRenderTopmost(win);
            SuppressActivationScrollSnap(win);

            // Centralized nested-modal foreground fix. A modal-of-a-modal on
            // Win32 (with ShowInTaskbar=false) does not reliably front; forcing
            // Activate once shown fixes it and is a no-op where it already
            // fronts (e.g. X11). Also re-clamps position in case the window
            // landed on a different screen than predicted.
            win.Opened += (_, _) =>
            {
                try { win.Activate(); } catch { }
                try { ClampIntoScreen(win); } catch { }
            };
        }

        // ── Global UI scale (#809 / S2 #811) ─────────────────────────────────

        /// <summary>
        /// Wraps a window's content in a <see cref="LayoutTransformControl"/>
        /// driven by <see cref="UiScaleService.Scale"/>, so the whole dialog —
        /// text, fields, padding — grows/shrinks with the global UI-scale setting.
        /// A layout transform (not a render transform) re-measures the content, so
        /// a <c>SizeToContent</c> window resizes and a fixed-size window's declared
        /// Width/Height/Min are scaled to match; the existing screen-fit clamp then
        /// keeps a scaled-up window on-screen (with the inner ScrollViewer taking
        /// any overflow).
        ///
        /// Excluded per epic scope: the render window (<see cref="MainWindow"/>)
        /// and <see cref="SplashWindow"/> — both bypass <see cref="Prepare"/>
        /// anyway, so the type guard is defence-in-depth. Idempotent: a window
        /// re-run through <see cref="Prepare"/> is not wrapped twice (and its
        /// change subscription is not duplicated).
        ///
        /// KNOWN LIMIT (S3 #812 addresses it): popups/flyouts/combobox dropdowns/
        /// tooltips render as separate top-levels outside this control and are not
        /// scaled here; a global base font-size token covers their text.
        /// </summary>
        internal static void AttachUiScale(Window win)
        {
            // Never scale the render surface or the splash.
            if (win is MainWindow or SplashWindow) return;

            // Content must be a Control and not already wrapped (idempotent).
            if (win.Content is not Control body || body is LayoutTransformControl)
                return;

            var transform = new ScaleTransform(1, 1);
            win.Content = null;                 // detach before reparenting
            var host = new LayoutTransformControl
            {
                LayoutTransform = transform,
                Child = body,
            };
            win.Content = host;

            // The size at 100 %. NaN Width/Height means the window is SizeToContent
            // on that axis — leave it to the transform's re-measure rather than
            // pinning a scaled pixel size. MinWidth/MinHeight default to 0, which
            // scales harmlessly.
            double baseW = win.Width, baseH = win.Height;
            double baseMinW = win.MinWidth, baseMinH = win.MinHeight;

            // #825: a size that is given later, by hand or by a saved workspace, counts
            // from then on. A size the window only gets because the screen is too small
            // for the one asked for does not (nor does a maximised one): afterwards the
            // window is to have its own size again. Both arrive as a change of Width and
            // Height, but when it is the system's, Resized follows in the same call and
            // says why. While it opens, a window also writes down itself what it got.
            double scale = UiScaleService.Scale;
            bool applying = false, opening = false;
            double? wasW = null, wasH = null;   // to go back to, if the change turns out to be the system's
            void Certain() => wasW = wasH = null;
            win.PropertyChanged += (_, e) =>
            {
                if (e.Property == Visual.IsVisibleProperty) { Certain(); opening = win.IsVisible; }   // what was set before Show was asked for
                if (applying || opening || (e.Property != Layoutable.WidthProperty && e.Property != Layoutable.HeightProperty)) return;
                if (e.Property == Layoutable.WidthProperty) { wasW ??= baseW; baseW = win.Width / scale; }
                else { wasH ??= baseH; baseH = win.Height / scale; }
                Dispatcher.UIThread.Post(Certain, DispatcherPriority.Send);
            };
            win.Opened += (_, _) => opening = false;
            win.Resized += (_, e) =>
            {
                if (e.Reason != WindowResizeReason.User) { baseW = wasW ?? baseW; baseH = wasH ?? baseH; }
                Certain();
            };

            void Apply(double s)
            {
                scale = s;
                applying = true;
                transform.ScaleX = s;
                transform.ScaleY = s;
                if (!double.IsNaN(baseW)) win.Width = baseW * s;
                if (!double.IsNaN(baseH)) win.Height = baseH * s;
                win.MinWidth = baseMinW * s;
                win.MinHeight = baseMinH * s;
                applying = false;
                // Growth can push a window off-screen; nudge it back (no-op before
                // the window is shown — Bounds is empty then, and the Opened clamp
                // handles the first show).
                try { ClampIntoScreen(win); } catch { }
            }

            Apply(UiScaleService.Scale);

            void OnScaleChanged(double s) => Apply(s);
            UiScaleService.ScaleChanged += OnScaleChanged;
            win.Closed += (_, _) => UiScaleService.ScaleChanged -= OnScaleChanged;

            // Ctrl+= / Ctrl+- / Ctrl+0 shortcuts (#809 / S4 #813). Attached to
            // every scaled window (i.e. all non-render/splash windows — the same
            // exclusion the wrap uses), so the shortcuts work from any dialog.
            AttachUiScaleShortcuts(win);

            // #2471 — the small windows without a frame (mini map, HUDs, panels): Windows 11
            // would cut their corners, and with them the picture.
            if (win.WindowDecorations == WindowDecorations.None)
                Win32Properties.SetWindowCornerPreference(win, Win32Properties.WindowCornerPreference.DoNotRound);
        }

        /// <summary>#2471 — height of FF's own title bar inside <paramref name="win"/>, 0 if it has none. Sizes
        /// are saved without it.</summary>
        public static double TitleBarHeightOf(Window win) => (win as PanelHostWindow)?.TitleBarHeight ?? 0;

        /// <summary>#2471 — pinned tool windows and the render window's On Top: put all of them right.</summary>
        public static void RefreshOnTop() => StayOnTop.Refresh();

        /// <summary>#841 — attach ONLY the Ctrl+= / Ctrl+- / Ctrl+0 UI-scale
        /// accelerators, without the LayoutTransform wrap that
        /// <see cref="AttachUiScale"/> applies. Used for the render window
        /// (<c>MainWindow</c>), which is excluded from visual scaling but should
        /// still let the user drive the global UI scale from the keyboard rather
        /// than having to focus a dialog first. Bubbling + handledEventsToo so a
        /// focused control's own key handling doesn't mask the accelerator.</summary>
        internal static void AttachUiScaleShortcuts(Window win) =>
            win.AddHandler(InputElement.KeyDownEvent, OnUiScaleKey,
                RoutingStrategies.Bubble, handledEventsToo: true);

        /// <summary>#1245 — F8 (false: pause / resume) and Shift+F8 (true: stop) in any window; set by the shell.</summary>
        public static Action<bool>? AnimationKey { get; set; }

        /// <summary>#2504 — Ctrl+Q in any window: Close Program; set by the shell.</summary>
        public static Action? CloseProgramKey { get; set; }

        private static void OnUiScaleKey(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Q && e.KeyModifiers == KeyModifiers.Control && CloseProgramKey != null)
            {
                CloseProgramKey();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.F8 && e.KeyModifiers is (KeyModifiers.None or KeyModifiers.Shift) && AnimationKey != null)
            {
                AnimationKey(e.KeyModifiers == KeyModifiers.Shift);
                e.Handled = true;
                return;
            }
            // #2467 — F7 in any window: the render window away (to the taskbar) and back,
            // while an editor has the render docked.
            if (e.Key == RenderStage.AwayKey && e.KeyModifiers == KeyModifiers.None && RenderStage.Of(ActiveMainWindow) is { } stage)
            {
                stage.Toggle();
                e.Handled = true;
                return;
            }
            if (!e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            switch (e.Key)
            {
                case Key.OemPlus:
                case Key.Add:
                    UiScaleService.Increase();
                    e.Handled = true;
                    break;
                case Key.OemMinus:
                case Key.Subtract:
                    UiScaleService.Decrease();
                    e.Handled = true;
                    break;
                case Key.D0:
                case Key.NumPad0:
                    UiScaleService.Reset();
                    e.Handled = true;
                    break;
            }
        }

        // ── Scroll snap-back on activation (#657) ────────────────────────────

        /// <summary>
        /// Kills the "clicking an inactive dialog snaps its ScrollViewer back to
        /// the pre-scroll position" bug (#657).
        ///
        /// Stock Avalonia behaviour: while a dialog is inactive you can still
        /// mouse-wheel its <c>ScrollViewer</c> (offset moves), but focus stays on
        /// whatever control was focused at the *original* offset. The click that
        /// activates the window makes Avalonia restore focus to that control, which
        /// raises <see cref="Control.RequestBringIntoViewEvent"/>, and the
        /// ScrollViewer scrolls it back into view — undoing the wheel scroll and
        /// forcing the user to re-scroll and re-click.
        ///
        /// This is timing-hostile: the focus-restore bring-into-view does not fire
        /// at a fixed point relative to the activating click. The first activation
        /// of a window fires it synchronously (early), but every re-activation
        /// defers it to a later frame — so any "suppress between Activated and the
        /// next input event" flag (PRs #658 / first cut of #721) worked once per
        /// window and then leaked. So we do not race it.
        ///
        /// Instead, on every <see cref="WindowBase.Activated"/> we snapshot the
        /// offset of every ScrollViewer in the window — at that instant it is still
        /// the offset the user scrolled to — and <em>hold</em> it: block the
        /// focus-restore bring-into-view (no flicker in the synchronous case) and,
        /// as a backstop for the deferred case, re-assert the snapshot on any
        /// <see cref="ScrollViewer.ScrollChangedEvent"/> that moves off it. The
        /// hold ends the moment the user actually scrolls again (a real wheel tick
        /// is their intent, not the snap) or after a short timeout, whichever comes
        /// first, and re-arms on the next activation. All state is per-window
        /// closure, so concurrently open dialogs never interfere.
        /// </summary>
        private static void SuppressActivationScrollSnap(Window win)
        {
            var desired = new Dictionary<ScrollViewer, Vector>();
            bool holding = false;

            win.Activated += (_, _) =>
            {
                desired.Clear();
                foreach (var sv in win.GetVisualDescendants().OfType<ScrollViewer>())
                    desired[sv] = sv.Offset;
                if (desired.Count == 0) return;

                holding = true;
                // Release after the activation burst settles (generous — the
                // deferred snap lands within a few frames). A real user scroll
                // ends it sooner via the wheel handler below.
                DispatcherTimer.RunOnce(() => holding = false, TimeSpan.FromMilliseconds(500));
            };

            // Block the focus-restore bring-into-view outright while holding — this
            // is the no-flicker path for the synchronous (first-activation) case.
            win.AddHandler(
                Control.RequestBringIntoViewEvent,
                (_, e) => { if (holding) e.Handled = true; },
                RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
                handledEventsToo: true);

            // Backstop for the deferred case: if the snap slips past (offset set
            // directly, or bring-into-view fired after a frame), put the offset
            // back to what the user had. Forcing it raises ScrollChanged again but
            // then Offset == desired, so it settles without looping.
            win.AddHandler(
                ScrollViewer.ScrollChangedEvent,
                (s, _) =>
                {
                    if (!holding || s is not ScrollViewer sv) return;
                    if (desired.TryGetValue(sv, out var want) && sv.Offset != want)
                        sv.Offset = want;
                },
                RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
                handledEventsToo: true);

            // A wheel tick after activation is genuine user intent — stop holding
            // immediately so the user stays in control of the scroll.
            win.AddHandler(
                InputElement.PointerWheelChangedEvent,
                (_, _) => holding = false,
                RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
                handledEventsToo: true);
        }

        // ── Topmost inheritance ──────────────────────────────────────────────

        /// <summary>
        /// Floats <paramref name="win"/> above the render window whenever that
        /// window is always-on-top — Mini / Toy / Span modes make it borderless
        /// Topmost, and the "On Top" toggle sets it too. Without this, a dialog
        /// (worse, a nested modal-of-a-modal, which does not reliably front on
        /// Win32) opens *behind* the topmost render surface and is unreachable —
        /// the user cannot see or move it (Avalonia has no Ctrl+Space to summon
        /// it). This is the general fix for #52 (Video Settings invisible when
        /// launched from Slideshow Settings in Mini/Toy mode); the per-launcher
        /// Topmost-matching in the Relief 3D / Lighting FX openers was the same
        /// fix applied one window at a time.
        /// </summary>
        private static void MatchRenderTopmost(Window win)
        {
            try
            {
                var main = ActiveMainWindow;
                if (main != null && main.Topmost && !ReferenceEquals(win, main))
                    win.Topmost = true;
            }
            catch { }
        }

        // ── Live persistent-window registry (#433 slice 2/3 — #470) ──────────
        //
        // WindowService owns window *opening* but historically tracked nothing
        // live except the lone Lighting/FX instance; the satellite editors track
        // themselves through scattered fields in MainWindow / AvaloniaShellBootstrap.
        // The workspace feature needs one place to ask "which persistent (modeless)
        // windows exist, where, on which monitor" (capture) and to reopen one by
        // role (restore). This registry is that place.
        //
        // Windows are held by WeakReference so a closed window that the owner also
        // dropped can be GC'd; a Closed handler prunes the entry eagerly too. The
        // satellite windows use Show/Hide (not Close) and stay alive in their
        // owner's field, so Find() returns them even while hidden — callers check
        // IsVisible themselves. Modal dialogs are never registered (out of scope).

        private static readonly Dictionary<WindowRole, WeakReference<Window>> s_registry = new();
        private static readonly Dictionary<WindowRole, Action> s_openers = new();
        private static readonly Dictionary<string, WeakReference<Window>> s_cards = new(StringComparer.Ordinal);   // #2111
        private static readonly object s_regGate = new();

        /// <summary>Register (or replace) the live window for a role. Idempotent:
        /// re-registering a role swaps in the new window. Auto-unregisters when
        /// the window closes (a window reused via Show/Hide is never closed, so it
        /// stays registered across hide cycles — correct).</summary>
        public static void RegisterWindow(WindowRole role, Window win)
        {
            if (win == null) return;
            lock (s_regGate) s_registry[role] = new WeakReference<Window>(win);
            win.Closed += OnRegisteredWindowClosed;

            // #500 — right-drag on a workspace-aware panel moves the whole UI as
            // one unit. Every registered window is workspace-aware EXCEPT the
            // render window: it keeps the right button for zoom/context menu, so
            // it may translate with the group but must never originate the drag.
            if (role != WindowRole.RenderWindow)
                Input.UnitDragBehavior.Attach(win);
        }

        /// <summary>#2111 — register the window of one detached Control Center card. Like
        /// <see cref="RegisterWindow"/>, but keyed by the card, since they all have the role
        /// <see cref="WindowRole.DetachedCard"/>.</summary>
        public static void RegisterCard(string key, Window win)
        {
            if (win == null || string.IsNullOrEmpty(key)) return;
            lock (s_regGate) s_cards[key] = new WeakReference<Window>(win);
            win.Closed += OnRegisteredWindowClosed;
            Input.UnitDragBehavior.Attach(win);
        }

        /// <summary>#2111 — the open window of a card, or null.</summary>
        public static Window? FindCard(string key)
        {
            lock (s_regGate) return s_cards.TryGetValue(key, out var wr) && wr.TryGetTarget(out var w) ? w : null;
        }

        /// <summary>#2111 — the card a window shows, or null when it is not a card window.</summary>
        public static string? CardKeyOf(Window win)
        {
            lock (s_regGate)
                foreach (var kv in s_cards)
                    if (kv.Value.TryGetTarget(out var w) && ReferenceEquals(w, win)) return kv.Key;
            return null;
        }

        private static void OnRegisteredWindowClosed(object? sender, EventArgs e)
        {
            if (sender is Window w)
            {
                w.Closed -= OnRegisteredWindowClosed;
                lock (s_regGate)
                {
                    // Only drop the entry if it still points at this window — a
                    // role re-registered to a different window must survive an old
                    // window's late Closed.
                    foreach (var kv in s_registry)
                    {
                        if (kv.Value.TryGetTarget(out var target) && ReferenceEquals(target, w))
                        {
                            s_registry.Remove(kv.Key);
                            break;
                        }
                    }
                    foreach (var kv in s_cards)
                    {
                        if (kv.Value.TryGetTarget(out var target) && ReferenceEquals(target, w))
                        {
                            s_cards.Remove(kv.Key);
                            break;
                        }
                    }
                }
            }
        }

        /// <summary>Explicitly drop a role's registration (rarely needed — Closed
        /// prunes automatically).</summary>
        public static void UnregisterWindow(WindowRole role)
        {
            lock (s_regGate) s_registry.Remove(role);
        }

        /// <summary>The live window for a role, or null when never registered or
        /// already collected. May be hidden — callers check <c>IsVisible</c>.</summary>
        public static Window? Find(WindowRole role)
        {
            lock (s_regGate)
            {
                if (s_registry.TryGetValue(role, out var wr) && wr.TryGetTarget(out var w))
                    return w;
                s_registry.Remove(role); // prune a dead entry
                return null;
            }
        }

        /// <summary>Every currently-live registered window with its role, pruning
        /// collected entries. Includes hidden windows — the caller decides what
        /// "open" means (typically <c>Window.IsVisible</c>). Snapshot, safe to
        /// enumerate while windows open/close. Detached cards (#2111) come last, all
        /// with the role <see cref="WindowRole.DetachedCard"/>.</summary>
        public static IReadOnlyList<(WindowRole Role, Window Window)> RegisteredWindows()
        {
            var live = new List<(WindowRole, Window)>();
            lock (s_regGate)
            {
                var dead = new List<WindowRole>();
                foreach (var kv in s_registry)
                {
                    if (kv.Value.TryGetTarget(out var w)) live.Add((kv.Key, w));
                    else dead.Add(kv.Key);
                }
                foreach (var role in dead) s_registry.Remove(role);

                var deadCards = new List<string>();
                foreach (var kv in s_cards)
                {
                    if (kv.Value.TryGetTarget(out var w)) live.Add((WindowRole.DetachedCard, w));
                    else deadCards.Add(kv.Key);
                }
                foreach (var key in deadCards) s_cards.Remove(key);
            }
            return live;
        }

        /// <summary>Register an opener delegate for a role — the action that opens
        /// that window from scratch (the existing OpenUserEquationEditor /
        /// ShowColorThemeEditor / ToggleMiniMap style entry points). Slice 3's
        /// restore uses <see cref="Open"/> to reopen a role that was saved-visible
        /// but is currently closed. Idempotent; last registration wins.</summary>
        public static void RegisterOpener(WindowRole role, Action opener)
        {
            if (opener == null) return;
            lock (s_regGate) s_openers[role] = opener;
        }

        /// <summary>Ensure the role's window is open and fronted. If a live window
        /// is registered it is shown/activated; otherwise the registered opener (if
        /// any) is invoked. Returns true when an open path existed (window or
        /// opener), false when the role can't be opened. Must run on the UI thread.</summary>
        public static bool Open(WindowRole role)
        {
            var win = Find(role);
            if (win is { IsVisible: true })
            {
                try { win.Activate(); } catch { }
                return true;
            }

            // Not visible — either closed (Find null) or merely hidden (some
            // windows Hide() rather than Close, e.g. the Color-Theme editor).
            // Prefer the opener so the shell visibility flag + owner wiring stay
            // consistent (a bare win.Show() bypasses SyncEditor and leaves the
            // flag false). Fall back to Show() only when there is no opener.
            Action? opener;
            lock (s_regGate) s_openers.TryGetValue(role, out opener);
            if (opener != null)
            {
                try { opener(); } catch { }
                return true;
            }
            if (win != null)
            {
                try { win.Show(); win.Activate(); } catch { }
                return true;
            }
            return false;
        }

        // ── Screen resolution ────────────────────────────────────────────────

        /// <summary>
        /// Chooses the target screen: for <see cref="Placement.SecondaryMonitor"/>
        /// the first non-primary screen if present, otherwise the owner's
        /// current screen (falling back to primary).
        /// </summary>
        private static Screen? ResolveScreen(Window win, Window? owner, Placement placement)
        {
            try
            {
                var screens = owner?.Screens ?? win.Screens;
                if (screens == null) return null;

                if (placement == Placement.SecondaryMonitor)
                {
                    var secondary = screens.All.FirstOrDefault(s => !s.IsPrimary);
                    if (secondary != null) return secondary;
                }

                if (owner != null)
                {
                    var s = screens.ScreenFromWindow(owner);
                    if (s != null) return s;
                }

                return screens.Primary ?? screens.All.FirstOrDefault();
            }
            catch
            {
                return null;
            }
        }

        // ── Screen-fit clamp ─────────────────────────────────────────────────

        /// <summary>
        /// Constrains a window so it can never exceed the target screen's
        /// working area (× <paramref name="fitFraction"/>). Setting
        /// MaxWidth/MaxHeight before show makes SizeToContent windows fit small
        /// monitors instead of overflowing the top/bottom of the display.
        /// </summary>
        private static void ApplyScreenFit(Window win, Screen? screen, double fitFraction)
        {
            if (screen == null) return;
            double scaling = screen.Scaling <= 0 ? 1.0 : screen.Scaling;
            double waW = screen.WorkingArea.Width / scaling;
            double waH = screen.WorkingArea.Height / scaling;
            double frac = fitFraction <= 0 || fitFraction > 1 ? DefaultFitFraction : fitFraction;

            win.MaxWidth = Math.Max(240, waW * frac);
            win.MaxHeight = Math.Max(200, waH * frac);
        }

        // ── Placement ────────────────────────────────────────────────────────

        private static void ApplyPlacement(Window win, Window? owner, Screen? screen, Placement placement)
        {
            switch (placement)
            {
                case Placement.CenterOwner when owner != null:
                    win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                    break;

                case Placement.CenterScreen:
                case Placement.SecondaryMonitor:
                    // WindowStartupLocation.CenterScreen centers on the primary
                    // screen only, so for an explicit/secondary screen we place
                    // manually once the window has measured (see Opened clamp).
                    win.WindowStartupLocation = WindowStartupLocation.Manual;
                    if (screen != null)
                        CenterOnScreen(win, screen);
                    break;

                default:
                    win.WindowStartupLocation = owner != null
                        ? WindowStartupLocation.CenterOwner
                        : WindowStartupLocation.CenterScreen;
                    break;
            }
        }

        /// <summary>Centers a window on the given screen using its declared
        /// Width/Height (best-effort before final measure; the Opened clamp
        /// corrects any overflow).</summary>
        private static void CenterOnScreen(Window win, Screen screen)
        {
            double scaling = screen.Scaling <= 0 ? 1.0 : screen.Scaling;
            var wa = screen.WorkingArea;
            double w = double.IsNaN(win.Width) ? win.MinWidth : win.Width;
            double h = double.IsNaN(win.Height) ? win.MinHeight : win.Height;
            int px = wa.X + (int)Math.Max(0, (wa.Width - w * scaling) / 2);
            int py = wa.Y + (int)Math.Max(0, (wa.Height - h * scaling) / 2);
            win.Position = new PixelPoint(px, py);
        }

        /// <summary>
        /// After the window is shown and measured, nudges it fully back onto its
        /// screen if any edge spilled past the working area — the structural
        /// guard against off-screen title bars / clipped buttons on small
        /// displays.
        /// </summary>
        private static void ClampIntoScreen(Window win)
        {
            var screen = win.Screens?.ScreenFromWindow(win)
                         ?? win.Screens?.Primary;
            if (screen == null) return;

            var wa = screen.WorkingArea;
            double scaling = screen.Scaling <= 0 ? 1.0 : screen.Scaling;
            int winW = (int)Math.Round(win.Bounds.Width * scaling);
            int winH = (int)Math.Round(win.Bounds.Height * scaling);

            int x = win.Position.X;
            int y = win.Position.Y;

            if (x + winW > wa.X + wa.Width) x = wa.X + wa.Width - winW;
            if (y + winH > wa.Y + wa.Height) y = wa.Y + wa.Height - winH;
            if (x < wa.X) x = wa.X;
            if (y < wa.Y) y = wa.Y;

            if (x != win.Position.X || y != win.Position.Y)
                win.Position = new PixelPoint(x, y);
        }

        // ── Workspace capture/restore helpers (#433 slice 3 — #471) ──────────

        /// <summary>Record the monitor a window currently sits on: its index in
        /// the screen list plus pixel bounds. Null when screens are unavailable.
        /// Restore matches by index, then bounds, then falls back to the primary
        /// screen (see <see cref="EnsureOnScreen"/>).</summary>
        public static MonitorRef? CaptureMonitor(Window win)
        {
            try
            {
                var screens = win.Screens;
                if (screens == null) return null;
                var s = screens.ScreenFromWindow(win) ?? screens.Primary;
                if (s == null) return null;

                var all = screens.All;
                int idx = -1;
                for (int i = 0; i < all.Count; i++)
                    if (ReferenceEquals(all[i], s)) { idx = i; break; }

                var b = s.Bounds;
                return new MonitorRef { Index = idx, X = b.X, Y = b.Y, Width = b.Width, Height = b.Height };
            }
            catch { return null; }
        }

        /// <summary>Public wrapper over the internal clamp: nudge a window fully
        /// back onto a screen if any edge spilled off (or it landed off every
        /// screen — <c>ScreenFromWindow</c> then falls to the primary). The
        /// graceful-degradation net when a saved monitor is gone.</summary>
        public static void EnsureOnScreen(Window win)
        {
            try { ClampIntoScreen(win); } catch { }
        }
    }
}
