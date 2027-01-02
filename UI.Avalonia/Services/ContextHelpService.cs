// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/Services/ContextHelpService.cs
//
// #2093 (help uplift H4, epic #2089) — contextual help in every window.
// Install() adds class handlers on TopLevel, so F1, Shift+F1 and right-click
// work in the main window, every PanelHostWindow, the editors and the
// detached Control Center sections without each view wiring them:
//
//   F1          help for the focused control, or the one under the pointer;
//               it walks up to the control's section and form (Help.Topic),
//               then the active fractal type for a type-specific form, then
//               Help home (HelpContextMap.ResolveChain). In a form window the
//               help opens in the drawer beside it; in the main window and the
//               help windows it opens in the Help Centre (and F1 again in the
//               main window closes it, as before).
//   Shift+F1    "What's this?": WhatsThisOverlay outlines every control with
//               a topic; the next click opens its help, Esc cancels.
//   Right-click "? Help on '<label>'  F1" at the top of the control's own
//               context menu (its other items stay); a control or form
//               background with help but no menu gets a menu of that one item.
//   Focus       FocusChanged tells the pinned drawer and the Help Centre's
//               Follow focus what the user is on.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

using FracturingFog.Help;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.ViewModels;
using FracturingFog.UI.Avalonia.Views;

using HelpProps = FracturingFog.UI.Avalonia.Controls.Help;

namespace FracturingFog.UI.Avalonia.Services;

/// <summary>What contextual help found for a control.</summary>
/// <param name="Top">The window (or popup) the control is in.</param>
/// <param name="Source">The control the user is on.</param>
/// <param name="HitControl">The control whose Help.Topic matched; null for the type / home steps.</param>
/// <param name="Label">Name to show ("Help on '…'", the drawer's title).</param>
/// <param name="FormTitle">The window's title.</param>
public sealed record HelpContextInfo(
    TopLevel? Top,
    Control? Source,
    Control? HitControl,
    HelpResolution Resolution,
    string Label,
    string FormTitle,
    IReadOnlyList<HelpFact> Facts)
{
    public HelpTarget Target => Resolution.Target;
}

internal static class ContextHelpService
{
    /// <summary>The active fractal type's name (for type-specific forms); set by MainWindow.</summary>
    public static Func<string?>? CurrentFractalType { get; set; }

    /// <summary>The Help.Topic → page map, built once from the embedded docs.</summary>
    public static HelpContextMap Map => HelpCentreViewModel.ContextMap;

    /// <summary>Raised (coalesced, on the UI thread) when focus moves to a
    /// control in a window other than the help windows.</summary>
    public static event Action<HelpContextInfo>? FocusChanged;

    private static bool s_installed;
    private static readonly ConditionalWeakTable<TopLevel, StrongBox<Point>> s_pointer = new();
    private static readonly ConditionalWeakTable<MenuItem, HelpContextInfo> s_menuInfo = new();
    private static readonly object HelpItemTag = new();
    private static readonly object HelpSeparatorTag = new();
    private static HelpContextInfo? s_pendingMenu;
    private static object? s_pendingSource;
    private static Control? s_focusPending;
    private static bool s_focusPosted;

    /// <summary>Adds the class handlers (once per process).</summary>
    public static void Install()
    {
        if (s_installed) return;
        s_installed = true;
        InputElement.KeyDownEvent.AddClassHandler<TopLevel>(OnKeyDown, RoutingStrategies.Tunnel);
        InputElement.KeyUpEvent.AddClassHandler<TopLevel>(OnKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerMovedEvent.AddClassHandler<TopLevel>(OnPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        Control.ContextRequestedEvent.AddClassHandler<TopLevel>(OnContextRequestedTunnel, RoutingStrategies.Tunnel);
        Control.ContextRequestedEvent.AddClassHandler<TopLevel>(OnContextRequestedBubble, RoutingStrategies.Bubble);
        InputElement.GotFocusEvent.AddClassHandler<TopLevel>(OnGotFocus, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    // ── Keys ─────────────────────────────────────────────────────────────

    // Esc cancels "What's this?" before a dialog's Esc-to-close sees it
    // (class handlers run before the window's own handlers).
    private static void OnKeyDown(TopLevel top, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && WhatsThisOverlay.Cancel(top)) e.Handled = true;
    }

    private static void OnKeyUp(TopLevel top, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (WhatsThisOverlay.Cancel(top)) e.Handled = true;
            return;
        }
        if (e.Key != Key.F1) return;
        if (e.KeyModifiers == KeyModifiers.Shift)
        {
            e.Handled = true;
            WhatsThisOverlay.Start(top);
            return;
        }
        if (e.KeyModifiers != KeyModifiers.None) return;
        e.Handled = true;
        WhatsThisOverlay.Cancel(top);
        Open(Describe(PickSource(top), top), toggleInMainWindow: true);
    }

    private static void OnPointerMoved(TopLevel top, PointerEventArgs e)
    {
        var p = e.GetPosition(top);
        if (s_pointer.TryGetValue(top, out var box)) box.Value = p;
        else s_pointer.Add(top, new StrongBox<Point>(p));
    }

    // The focused control, unless the control under the pointer has help of
    // its own and focus doesn't (focus sits on the window, or only its form
    // has a topic): F1 means "help for what I'm on".
    private static Control? PickSource(TopLevel top)
    {
        var focused = top.FocusManager?.GetFocusedElement() as Control;
        if (focused != null && !ReferenceEquals(TopLevel.GetTopLevel(focused), top)) focused = null;
        Control? hovered = null;
        if (s_pointer.TryGetValue(top, out var box))
            hovered = TaggedAt(top, box.Value) ?? top.InputHitTest(box.Value) as Control;
        if (focused == null || ReferenceEquals(focused, top)) return hovered ?? top;
        if (hovered == null) return focused;

        var f = Describe(focused, top);
        var hv = Describe(hovered, top);
        if (hv.Resolution.Step != HelpResolveStep.Topic) return focused;
        if (f.Resolution.Step != HelpResolveStep.Topic) return hovered;
        // Both have topics: the deeper match wins (the hovered slider over
        // the form the focus is in).
        if (f.HitControl != null && hv.HitControl != null && !ReferenceEquals(f.HitControl, hv.HitControl)
            && hv.HitControl.GetVisualAncestors().Contains(f.HitControl))
            return hovered;
        return focused;
    }

    // The smallest visible control with a topic under the point. Hit testing
    // alone misses most of them: inspector rows and slider tracks have no
    // background, so the hit lands on the scroll presenter behind them.
    private static Control? TaggedAt(TopLevel top, Point p)
    {
        Control? best = null;
        double bestArea = double.MaxValue;
        foreach (var c in top.GetVisualDescendants().OfType<Control>())
        {
            if (HelpProps.GetTopic(c) is not { Length: > 0 } || !c.IsEffectivelyVisible) continue;
            if (c.TranslatePoint(default, top) is not { } o) continue;
            var r = new Rect(o, c.Bounds.Size);
            if (!r.Contains(p)) continue;
            double area = r.Width * r.Height;
            if (area <= bestArea) { best = c; bestArea = area; }
        }
        return best;
    }

    // ── Describe ─────────────────────────────────────────────────────────

    /// <summary>The control's chain up to its window (visual parents, then
    /// logical / templated parents across popups).</summary>
    public static IEnumerable<Control> Up(Control? c)
    {
        StyledElement? v = c;
        for (int guard = 0; v != null && guard < 1024; guard++)
        {
            if (v is Control ctl) yield return ctl;
            if (v is Window) yield break;   // its host in Avalonia 12 names the window as its parent again
            v = (v as Visual)?.GetVisualParent() as StyledElement
                ?? v.Parent
                ?? v.TemplatedParent as StyledElement;
        }
    }

    /// <summary>What F1 would open for <paramref name="source"/>.</summary>
    public static HelpContextInfo Describe(Control? source, TopLevel? top = null)
    {
        top ??= source != null ? TopLevel.GetTopLevel(source) : null;
        string? type = null;
        try { type = CurrentFractalType?.Invoke(); } catch { }
        var topics = new List<string>();
        var owners = new List<Control>();
        bool typeSpecific = false;
        foreach (var c in Up(source))
        {
            if (HelpProps.GetTopic(c) is { Length: > 0 } t) { topics.Add(Expand(t, type)); owners.Add(c); }
            if (HelpProps.GetTypeSpecific(c)) typeSpecific = true;
        }
        var res = Map.ResolveChain(topics, type, typeSpecific);
        var hit = res.Index >= 0 ? owners[res.Index] : null;

        string label = (hit != null && !IsFormRoot(hit) ? LabelOf(hit) : null) ?? res.Target.Title;
        var facts = hit != null && IsControlLevel(hit) ? FactsFor(source, hit, label) : Array.Empty<HelpFact>();
        return new HelpContextInfo(top, source, hit, res, label, (top as Window)?.Title ?? "", facts);
    }

    /// <summary>Key that stands for the active fractal type's library page
    /// (the Params form, This fractal, the main window over the render).</summary>
    public const string CurrentTypeTopic = "type.current";

    private static string Expand(string topic, string? type)
        => type != null && topic.StartsWith(CurrentTypeTopic, StringComparison.OrdinalIgnoreCase)
            ? "type." + type + topic[CurrentTypeTopic.Length..]
            : topic;

    /// <summary>Where a Help.Topic opens now (<c>type.current</c> → the active type), or null.</summary>
    public static HelpTarget? Resolve(string topic)
    {
        string? type = null;
        try { type = CurrentFractalType?.Invoke(); } catch { }
        return Map.Resolve(Expand(topic, type));
    }

    private static bool IsFormRoot(Control c)
        => c is TopLevel || c is UserControl || c.Parent is TopLevel;

    private static bool IsControlLevel(Control c)
        => !IsFormRoot(c) && c is not (Expander or HeaderedContentControl or TabItem or Panel or Border or ScrollViewer);

    /// <summary>Name shown for a control: Help.Label, its header / content text, or its accessible name.</summary>
    public static string? LabelOf(Control c)
    {
        string? s = HelpProps.GetLabel(c);
        if (string.IsNullOrWhiteSpace(s))
            s = c switch
            {
                HeaderedContentControl { Header: string h } => h,
                HeaderedItemsControl { Header: string h } => h,
                MenuItem { Header: string h } => h,
                ContentControl { Content: string t } when c is not (UserControl or TopLevel) => t,
                TextBlock tb => tb.Text,
                _ => null,
            };
        // Not one made for screen readers (#2516): the page's title says more than half a tooltip.
        if (string.IsNullOrWhiteSpace(s) && !Controls.SpokenName.IsGiven(c)) s = AutomationProperties.GetName(c);
        if (string.IsNullOrWhiteSpace(s)) return null;
        s = s.Replace("_", "").Replace("…", "").Replace("...", "").Trim().TrimEnd(':').Trim();
        return s.Length == 0 ? null : s;
    }

    // Range / default / flag / shortcut from the control the user is on up to
    // the control that carries the topic (a slider's thumb up to the slider).
    private static IReadOnlyList<HelpFact> FactsFor(Control? source, Control hit, string label)
    {
        string? range = null, dflt = null, flag = null, shortcut = null;
        foreach (var c in Up(source))
        {
            range ??= RangeOf(c);
            dflt ??= HelpProps.GetDefault(c);
            flag ??= HelpProps.GetFlag(c);
            shortcut ??= HelpProps.GetShortcut(c)
                         ?? (c as Button)?.HotKey?.ToString()
                         ?? (c as MenuItem)?.InputGesture?.ToString();
            if (ReferenceEquals(c, hit)) break;
        }
        return HelpFacts.Build(label, range, dflt, flag, shortcut);
    }

    private static string? RangeOf(Control c)
    {
        static string F(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        return c switch
        {
            RangeBase r when r.Maximum > r.Minimum => F(r.Minimum) + " .. " + F(r.Maximum),
            NumericUpDown n when n.Maximum > n.Minimum && n.Maximum < 1e9m && n.Minimum > -1e9m
                => F((double)n.Minimum) + " .. " + F((double)n.Maximum),
            _ => null,
        };
    }

    // ── Open ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Shows help for <paramref name="info"/>: in a form window, the drawer
    /// beside it; in the main window, the drawer on its picture; in the help windows,
    /// without room on the picture, or when only Help home matched, the Help Centre.
    /// </summary>
    public static void Open(HelpContextInfo info, bool toggleInMainWindow = false)
    {
        var win = info.Top as Window ?? (info.Top as PopupRoot)?.ParentTopLevel as Window;
        bool main = win != null && ReferenceEquals(win, WindowService.ActiveMainWindow);
        // #2475: in the main window on the picture, when it has room and the Help Centre is not open.
        // F1 for the page shown, or on the drawer, closes it.
        if (main && HelpDrawer.InMain is { } drawer)
        {
            if (drawer.CanShow && info.Resolution.Step != HelpResolveStep.Home)
            {
                if (toggleInMainWindow && drawer.IsShown
                    && (drawer.Holds(info.Source) || HelpDrawer.Current is { } now && now.Label == info.Label && now.Target == info.Target))
                    drawer.Close();
                else HelpDrawer.Show(win!, info);
                return;
            }
            drawer.Close();
        }
        if (win == null || main || IsHelpWindow(win) || info.Resolution.Step == HelpResolveStep.Home)
        {
            if (main && toggleInMainWindow) HelpViewerLauncher.Toggle(win, info.Target.DocId, info.Target.Anchor);
            else HelpViewerLauncher.Show(win, info.Target.DocId, info.Target.Anchor, info.Target.Title);
            return;
        }
        HelpDrawer.Show(win, info);
    }

    /// <summary>Help for a control (a form's "?" button, a menu item).</summary>
    public static void OpenFor(Control source) => Open(Describe(source));

    /// <summary>The Help Centre and the help drawer.</summary>
    public static bool IsHelpWindow(TopLevel? w)
        => w is HelpDrawer.DrawerWindow
           || w is PanelHostWindow { Panel: HelpCentreView };

    // ── Right-click ──────────────────────────────────────────────────────

    // Tunnel: before the control's own menu opens, put "Help on …" at its top
    // (or hide ours when this control has no help). A control with help but no
    // menu is remembered for the bubble pass.
    private static void OnContextRequestedTunnel(TopLevel top, ContextRequestedEventArgs e)
    {
        s_pendingMenu = null;
        s_pendingSource = null;
        if (e.Source is not Control src || IsHelpWindow(top)) return;
        // The press often lands on a background behind the control (rows and
        // slider tracks aren't hit-testable), so use the tagged control under
        // the pointer when it sits inside the source.
        if (e.TryGetPosition(top, out var at) && TaggedAt(top, at) is { } deeper
            && !ReferenceEquals(deeper, src) && deeper.GetVisualAncestors().Contains(src))
            src = deeper;
        var info = Describe(src, top);
        bool has = info.Resolution.Step == HelpResolveStep.Topic;

        foreach (var c in Up(src))
        {
            if (c.ContextMenu is { ItemsSource: null } cm)
            {
                SyncHelpItem(cm.Items, has ? info : null);
                return;
            }
            if (c.ContextFlyout is MenuFlyout { ItemsSource: null } mf)
            {
                SyncHelpItem(mf.Items, has ? info : null);
                return;
            }
            if (c.ContextMenu != null || c.ContextFlyout != null) return;   // a menu we can't add to
        }
        if (has && !ReferenceEquals(top, WindowService.ActiveMainWindow))
        {
            s_pendingMenu = info;
            s_pendingSource = e.Source;
        }
    }

    // Bubble: nothing opened a menu for this control, so show one with just
    // "Help on …" (form backgrounds, labels, sliders without a menu).
    private static void OnContextRequestedBubble(TopLevel top, ContextRequestedEventArgs e)
    {
        var info = s_pendingMenu;
        var source = s_pendingSource;
        s_pendingMenu = null;
        s_pendingSource = null;
        if (info?.Source == null || e.Handled || !ReferenceEquals(e.Source, source)) return;
        var menu = new ContextMenu();
        SyncHelpItem(menu.Items, info);
        menu.Items.RemoveAt(1);   // no separator in a one-item menu
        e.Handled = true;
        menu.Open(info.Source);
    }

    private static void SyncHelpItem(ItemCollection items, HelpContextInfo? info)
    {
        var item = items.OfType<MenuItem>().FirstOrDefault(m => ReferenceEquals(m.Tag, HelpItemTag));
        var sep = items.OfType<Separator>().FirstOrDefault(s => ReferenceEquals(s.Tag, HelpSeparatorTag));
        if (info == null)
        {
            if (item != null) item.IsVisible = false;
            if (sep != null) sep.IsVisible = false;
            return;
        }
        if (item == null)
        {
            item = new MenuItem
            {
                Tag = HelpItemTag,
                InputGesture = new KeyGesture(Key.F1),
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x00)),
            };
            item.Click += (s, _) =>
            {
                if (s is MenuItem m && s_menuInfo.TryGetValue(m, out var i)) Open(i);
            };
            items.Insert(0, item);
            sep = new Separator { Tag = HelpSeparatorTag };
            items.Insert(1, sep);
        }
        item.IsVisible = true;
        if (sep != null) sep.IsVisible = items.Count > 2;
        item.Header = "? Help on '" + info.Label + "'";
        s_menuInfo.AddOrUpdate(item, info);
    }

    // ── Focus ────────────────────────────────────────────────────────────

    // Coalesced: tabbing fires several GotFocus events; the listeners only
    // need the last one, after the UI settles.
    private static void OnGotFocus(TopLevel top, RoutedEventArgs e)
    {
        if (FocusChanged == null || IsHelpWindow(top) || top is PopupRoot) return;
        if (e.Source is not Control c || HelpDrawer.InMain?.Holds(c) == true) return;
        s_focusPending = c;
        if (s_focusPosted) return;
        s_focusPosted = true;
        Dispatcher.UIThread.Post(() =>
        {
            s_focusPosted = false;
            var src = s_focusPending;
            s_focusPending = null;
            if (src == null || TopLevel.GetTopLevel(src) is not { } t) return;
            try { FocusChanged?.Invoke(Describe(src, t)); } catch { }
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Controls with help in a window, for the Help Centre's "On this form"
    /// list: each distinct section / control target once, in tree order.
    /// </summary>
    public static IReadOnlyList<HelpRailLink> FormTopics(TopLevel? top, int max = 40)
    {
        var list = new List<HelpRailLink>();
        if (top == null) return list;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var c in top.GetVisualDescendants().OfType<Control>())
        {
            if (HelpProps.GetTopic(c) is not { Length: > 0 } topic || IsFormRoot(c) || !c.IsEffectivelyVisible) continue;
            if (Resolve(topic) is not { } t) continue;
            if (!seen.Add(t.DocId + "#" + t.Anchor)) continue;
            list.Add(new HelpRailLink(LabelOf(c) ?? t.Title, t.DocId, t.Anchor));
            if (list.Count >= max) break;
        }
        return list;
    }
}
