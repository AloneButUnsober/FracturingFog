// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2467: the render window and the editors that have the render docked, together.
//
//   Size     The docked view the user works in decides the size the render is calculated at; the render
//            window shows the same picture, fitted. A render window that fills the screen (full screen,
//            span) decides for itself. With no docked view on the screen the render window decides.
//   Owner    An editor with the render docked stands on its own: it stays when the render window is
//            minimised. Otherwise it belongs to the render window and lies above it.
//   Put away The render window can go to the taskbar while an editor has the render, by a standing choice
//            or with F7. It is minimised, not hidden: Avalonia hides every owned window with its owner
//            and refuses to show a dialog on a hidden one, and the taskbar is a way back that always works.
//            Tool windows that are open then stay open: they belong to the editor until it is back.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

using FracturingFog.Models;
using FracturingFog.UI.Avalonia.Controls;
using FracturingFog.UI.Avalonia.Views;

namespace FracturingFog.UI.Avalonia.Services;

/// <summary>Who decides the render's size, who owns the editor windows, and where the render window is
/// (#2467). One per render window. UI thread.</summary>
public sealed class RenderStage
{
    private static readonly ConditionalWeakTable<Window, RenderStage> s_stages = new();

    /// <summary>The stage of a render window, or null.</summary>
    public static RenderStage? Of(Window? main) => main != null && s_stages.TryGetValue(main, out var s) ? s : null;

    private readonly Window _main;
    private readonly RenderSurfaceView? _surface;
    private readonly List<DockedRenderFrame> _frames = [];   // the one activated last is the last
    private readonly List<Window> _lent = [];
    private readonly DispatcherTimer _settle;
    private DockedRenderFrame? _leaving;
    private bool _away;         // put away here, so to be fetched back here
    private bool _byKey;        // and that by F7, not by the standing choice
    private bool _calledBack;   // the user fetched it while the render was docked: it stays
    private bool _updating;
    private (WindowState State, PixelPoint Position, Size Size) _before;

    /// <param name="main">The render window.</param>
    /// <param name="surface">Its picture.</param>
    public RenderStage(Window main, RenderSurfaceView? surface)
    {
        _main = main;
        _surface = surface;
        s_stages.Add(main, this);
        _settle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        _settle.Tick += (_, _) => { _settle.Stop(); Settle(); };
        main.PropertyChanged += (_, e) => { if (e.Property == Window.WindowStateProperty) OnMainState(); };
        main.Closing += OnMainClosing;
        main.Closed += (_, _) =>
        {
            _settle.Stop();
            foreach (var w in _frames.Select(f => f.Window).OfType<Window>().ToArray()) w.Close();   // no longer closed with it
        };
    }

    /// <summary>The render window fills the screens without being in full screen (span mode).</summary>
    public Func<bool>? MainFills { get; init; }

    /// <summary>A key pressed over a docked render that its controller has no use for: the render window's
    /// shortcuts.</summary>
    public Action<KeyEventArgs>? LeftOverKey { get; init; }

    /// <summary>What lies on the render window's picture (#2472).</summary>
    public RenderOverlay? Overlay { get; init; }

    /// <summary>The shortcut that puts the render window away and fetches it back, in any window.</summary>
    public const Key AwayKey = Key.F7;

    // ── the choice ──────────────────────────────────────────────────────

    private static bool? s_putAway;

    /// <summary>Put the render window away whenever an editor has the render docked. Kept between sessions.</summary>
    public static bool PutAwayWhileDocked
    {
        get => s_putAway ??= UiScaleStore.LoadPrefs().PutRenderWindowAway;
        set
        {
            if (PutAwayWhileDocked == value) return;
            s_putAway = value;
            var prefs = UiScaleStore.LoadPrefs();
            prefs.PutRenderWindowAway = value;
            UiScaleStore.SavePrefs(prefs);
            ChoiceChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    public static event EventHandler? ChoiceChanged;

    /// <summary>The user made the choice: it holds from now on, not from the next docking.</summary>
    public void Choose(bool putAway)
    {
        PutAwayWhileDocked = putAway;
        _calledBack = _byKey = false;
        Settle();
    }

    // ── docked frames ───────────────────────────────────────────────────

    internal void Enter(DockedRenderFrame f)
    {
        _frames.Add(f);
        f.Mirror.ScreenSizeChanged += OnChanged;
        f.Mirror.KeyLeftOver += OnKeyLeftOver;
        if (f.Window is not { } w) return;
        w.Opened += OnChanged;
        w.Activated += OnActivated;
        w.PropertyChanged += OnWindowChanged;
        if (w is PanelHostWindow p) p.Leaving += OnLeaving;
        Update();
    }

    internal void Leave(DockedRenderFrame f, Window? w)
    {
        _frames.Remove(f);
        f.Mirror.ScreenSizeChanged -= OnChanged;
        f.Mirror.KeyLeftOver -= OnKeyLeftOver;
        f.Mirror.Decides = false;
        if (w != null)
        {
            w.Opened -= OnChanged;
            w.Activated -= OnActivated;
            w.PropertyChanged -= OnWindowChanged;
            if (w is PanelHostWindow p) p.Leaving -= OnLeaving;
        }
        Update();
    }

    private void OnChanged(object? s, EventArgs e) => Update();
    private void OnKeyLeftOver(object? s, KeyEventArgs e) => LeftOverKey?.Invoke(e);

    private void OnActivated(object? s, EventArgs e)
    {
        int i = _frames.FindIndex(f => ReferenceEquals(f.Window, s));
        if (i < 0 || i == _frames.Count - 1) return;
        var f = _frames[i];
        _frames.RemoveAt(i);
        _frames.Add(f);
        Update();
    }

    private void OnWindowChanged(object? s, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty) Update();
    }

    // The window is about to hide or close, and would take what it owns along.
    private void OnLeaving(object? s, EventArgs e)
    {
        _leaving = _frames.Find(f => ReferenceEquals(f.Window, s));
        try
        {
            var next = Front();
            if (next == null) BringBack();
            else foreach (var w in Lent(s as Window)) Give(w, next.Window!);
            Update();
        }
        finally { _leaving = null; }
    }

    private bool Hosts(DockedRenderFrame f) => f != _leaving && f is { Mode: DockedRenderMode.Docked, Window.IsVisible: true };
    /// <summary>The render window is on the taskbar because it was put away here.</summary>
    public bool IsAway => _away;

    /// <summary>What <see cref="WantAway"/> asks for, without the pause that follows a change of layout.</summary>
    public void SettleNow() { _settle.Stop(); Settle(); }

    private static bool Seen(Window w) => w.IsVisible && w.WindowState != WindowState.Minimized;

    /// <summary>The docked frame on the screen the user worked in last.</summary>
    private DockedRenderFrame? Front() => _frames.FindLast(f => Hosts(f) && Seen(f.Window!));

    // ── size and owner ──────────────────────────────────────────────────

    /// <summary>Something changed: a mode, a window, a size.</summary>
    public void Update()
    {
        if (_updating) return;
        _updating = true;
        try
        {
            var front = Front();
            // Nobody sees it: no reason to calculate another size.
            var decider = Fills ? null : front ?? (_main.WindowState == WindowState.Minimized ? _frames.FindLast(Hosts) : null);
            foreach (var f in _frames.ToArray()) f.Mirror.Decides = f == decider;
            _surface?.RenderAt(decider?.Mirror.ScreenSize is { W: > 0, H: > 0 } s ? s : null);

            foreach (var f in _frames)
            {
                if (f.Window is not { IsVisible: true } w || f == _leaving) continue;
                if (Hosts(f)) { if (w.Owner != null) SetOwner(w, null); }
                else if (w.Owner == null && Seen(_main)) SetOwner(w, _main);
            }

            if (!_frames.Exists(Hosts)) _calledBack = false;
            _settle.Stop();
            if (WantAway != _away) _settle.Start();   // not in the middle of dragging the editor's edge
        }
        finally { _updating = false; }
    }

    private bool Fills => _main.WindowState == WindowState.FullScreen || MainFills?.Invoke() == true;

    // Not public in Avalonia, although the window follows it at once: Show(owner) is the only other way.
    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_Owner")]
    private static extern void SetOwner(WindowBase w, WindowBase? owner);

    /// <summary>What a new window or dialog belongs to: the render window, or while that is minimised the
    /// editor that has the render.</summary>
    public Window Owner => _main.WindowState == WindowState.Minimized && Front()?.Window is { } w ? w : _main;

    /// <summary>Show a tool window. It stays open when the render window comes and goes.</summary>
    public void Show(Window tool)
    {
        var owner = Owner;
        if (owner == tool) owner = _main;
        tool.Show(owner);
        if (owner != _main) _lent.Add(tool);
    }

    // ── put away and back ───────────────────────────────────────────────

    private bool WantAway
    {
        get
        {
            if (Fills || !_frames.Exists(Hosts)) return false;
            if (Front() == null) return _away;   // the editor is minimised itself: leave everything as it is
            return _byKey || (PutAwayWhileDocked && !_calledBack);
        }
    }

    private void Settle()
    {
        if (WantAway == _away) return;
        if (_away) BringBack(); else PutAway();
    }

    /// <summary>F7: away, or back. Does nothing without an editor that has the render.</summary>
    public void Toggle()
    {
        if (_main.WindowState == WindowState.Minimized) { CallBack(); _main.Activate(); }
        else if (Front() != null && !Fills) { PutAway(); _byKey = _away; }
    }

    private void PutAway()
    {
        if (_away || _main.WindowState == WindowState.Minimized || Front()?.Window is not { } editor) return;
        if (_main.OwnedWindows.Any(w => w.IsDialog)) { _settle.Start(); return; }   // it waits for an answer
        _before = (_main.WindowState, _main.Position, _main.Bounds.Size);
        foreach (var w in _main.OwnedWindows)
            if (w.IsVisible && w != editor && !MiniWindowTether.Ties(w)) { Give(w, editor); _lent.Add(w); }
        _away = true;
        _main.WindowState = WindowState.Minimized;
        editor.Activate();
    }

    /// <summary>The render window is on the screen again, as it was.</summary>
    public void BringBack()
    {
        bool away = _away;
        _away = _byKey = false;
        if (_main.WindowState == WindowState.Minimized) _main.WindowState = away ? _before.State : WindowState.Normal;
        else TakeBack();
    }

    /// <summary>The user wants to see it: back, and not away again until the next docking.</summary>
    public void CallBack() { BringBack(); _calledBack = _frames.Exists(Hosts); }

    private void OnMainState()
    {
        if (_main.WindowState != WindowState.Minimized)
        {
            if (_away) (_away, _byKey, _calledBack) = (false, false, true);   // by the user, from the taskbar: leave it there
            TakeBack();
        }
        Update();
    }

    /// <summary>State, place and size of the render window, or what they were when it was put away.</summary>
    public (WindowState State, PixelPoint Position, Size Size) Placement =>
        _away ? _before : (_main.WindowState, _main.Position, _main.Bounds.Size);

    private void TakeBack()
    {
        foreach (var w in _lent) if (w is { IsVisible: true, Owner: not null } && w.Owner != _main) SetOwner(w, _main);
        _lent.Clear();
    }

    private IEnumerable<Window> Lent(Window? by) => _lent.Where(w => w.IsVisible && ReferenceEquals(w.Owner, by)).ToArray();
    private static void Give(Window w, Window owner) => SetOwner(w, owner);

    // Avalonia asks owned windows before their owner closes. The editors that stand on their own are asked
    // here, and as before a window that only hides, or asks about unsaved changes, keeps the render window open.
    private void OnMainClosing(object? s, WindowClosingEventArgs e)
    {
        if (e.Cancel) return;
        foreach (var w in _frames.Select(f => f.Window).Where(w => w is { IsVisible: true, Owner: null }).ToArray())
        {
            bool closed = false;
            w!.Closed += (_, _) => closed = true;
            w.Close();
            if (!closed) e.Cancel = true;
        }
    }
}
