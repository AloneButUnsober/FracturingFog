// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Views/HelpDrawer.cs
//
// #2093 (help uplift H4) — opens the help drawer beside a form window. There
// is one drawer at a time: help for another form moves it there (its ‹ ›
// history and Pin carry over). It is a small window of its own, tethered to
// the form like the docked Help Centre (HelpDockTether): beside the form when
// the screen has room, inside its right edge when the form is wide. It
// closes with its form, on Esc, or with ×. While pinned it follows focus in
// its form (ContextHelpService.FocusChanged). For the main window it lies on
// the picture (#2475, RenderHelpDrawer).

using System;

using Avalonia.Controls;
using Avalonia.Media;

using FracturingFog.Help;
using FracturingFog.UI.Avalonia.Input;
using FracturingFog.UI.Avalonia.Services;
using FracturingFog.UI.Avalonia.ViewModels;

namespace FracturingFog.UI.Avalonia.Views;

internal static class HelpDrawer
{
    /// <summary>Width the drawer asks for beside its form (DIPs).</summary>
    public const double Width = 440;
    public const double MinWidth = 320;

    /// <summary>The drawer's window (a type of its own so the help code can tell it apart).</summary>
    public sealed class DrawerWindow : Window { }

    private static DrawerWindow? s_win;
    private static Window? s_owner;
    private static HelpDockTether? s_tether;
    private static HelpDrawerViewModel? s_vm;
    private static bool s_hooked;

    /// <summary>The drawer's current form, or null when it is closed.</summary>
    public static Window? Owner => s_win != null ? s_owner : InMain is { IsShown: true } m ? m.Window : null;

    /// <summary>The main window's drawer; set by MainWindow.</summary>
    public static RenderHelpDrawer? InMain { get; set; }

    /// <summary>What the open drawer shows, or null when it is closed.</summary>
    public static HelpDrawerEntry? Current => Owner != null ? s_vm?.Current : null;

    public static void Show(Window owner, HelpContextInfo info)
    {
        var entry = new HelpDrawerEntry(info.Target, info.Label, info.Facts);
        if (!s_hooked)
        {
            s_hooked = true;
            ContextHelpService.FocusChanged += OnFocusChanged;
        }

        if (s_vm != null && ReferenceEquals(Owner, owner))
        {
            s_vm.Show(entry);
            if (s_win != null) s_win.Title = "Help — " + entry.Label;
            return;
        }

        bool pinned = s_vm?.IsPinned ?? false;
        Close();

        // A new form gets a new view model: the old one's rendered page
        // controls are still parented in the closing drawer's view, and a
        // second view can't adopt them (InvalidOperationException, "already
        // has a visual parent"). Only Pin carries over.
        var vm = new HelpDrawerViewModel(entry);
        bool inMain = InMain is { CanShow: true } main && ReferenceEquals(main.Window, owner);
        vm.OpenInCentreRequested += (doc, anchor) =>
        {
            HelpViewerLauncher.Show(owner, doc, anchor, "Help");
            if (inMain) Close();   // it would cover the picture with the same page
        };
        vm.CloseRequested += Close;
        vm.IsPinned = pinned;
        s_vm = vm;
        if (inMain) { InMain!.Put(vm); return; }

        var win = new DrawerWindow
        {
            Title = "Help — " + entry.Label,
            Content = new HelpDrawerView { DataContext = vm },
            Width = Width,
            MinWidth = MinWidth,
            Height = Math.Max(360, owner.Bounds.Height),
            MinHeight = 240,
            CanResize = true,
            ShowInTaskbar = false,
            // Focus stays in the form, so a pinned drawer can follow it.
            ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Position = owner.Position,
            Background = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16)),
        };
        EscapeCloseBehavior.Attach(win);
        WindowService.AttachUiScale(win);
        s_win = win;
        s_owner = owner;
        owner.Closed += OnOwnerClosed;
        win.Closed += (_, _) =>
        {
            if (!ReferenceEquals(s_win, win)) return;
            s_tether?.Dispose();
            s_tether = null;
            if (s_owner != null) s_owner.Closed -= OnOwnerClosed;
            s_win = null;
            s_owner = null;
        };
        win.Show(owner);
        s_tether = new HelpDockTether(owner, win, Width, MinWidth, restore: false);
    }

    public static void Close()
    {
        InMain?.Close();
        var w = s_win;
        if (w == null) return;
        try { w.Close(); } catch { }
    }

    private static void OnOwnerClosed(object? sender, EventArgs e) => Close();

    // Pinned: follow focus through the form's controls.
    private static void OnFocusChanged(HelpContextInfo info)
    {
        if (Owner is not { } form || s_vm is not { IsPinned: true }) return;
        if (!ReferenceEquals(info.Top, form) || info.HitControl == null) return;
        if (info.Resolution.Step != HelpResolveStep.Topic) return;
        // Focus on something that isn't a control with help of its own (a
        // reset button, the search box, the section list) never makes the
        // drawer less specific: keep the last control's help when the new
        // place is the same section or just the same guide's top.
        var cur = s_vm.Current.Target;
        if (info.Facts.Count == 0 && cur.DocId == info.Target.DocId
            && (info.Target.Anchor == null || cur.Anchor == info.Target.Anchor)) return;
        s_vm.Show(new HelpDrawerEntry(info.Target, info.Label, info.Facts));
        if (s_win != null) s_win.Title = "Help — " + info.Label;
    }
}
