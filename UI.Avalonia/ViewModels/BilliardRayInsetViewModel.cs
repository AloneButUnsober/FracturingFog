// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ViewModels/BilliardRayInsetViewModel.cs (#1447)
//
// State of the chaotic-billiard ray-path inset: the real-space scene, the ray
// under the pointer (hover) and up to MaxPins pinned rays (Ctrl+click). The host
// supplies the tracing (UI.Avalonia does not reference the Engine): TraceAtPointer
// maps a pointer to the render's plane point and traces it, TraceAtPlane re-traces
// a pinned plane point after the parameters or the theme change, GetScene builds
// the disks and gates. Pins are kept as plane points, so they stay on the same
// launch through pans and zooms.
//
// #1504 — layout editing. Drag a disk to move it, wheel over a disk to resize it,
// double-click empty space to add one, right-click a disk to remove it. The first
// edit turns the layout into the Custom geometry seeded from the current disks.
// #1523 — Billiard Rays: a pixel is a point in real space, so a hover asks the host for
// every drawn ray through it (PrepareRays). That traces the whole sweep again, so it runs
// off the UI thread, one look-up at a time: while one runs, only the newest pointer
// position is kept. Ctrl+click pins the set; a pin keeps its launches.
//
// #1528 — undo / redo (Ctrl+Z / Ctrl+Y while the inset has focus), an optional snap grid for
// drags and added disks, and ReplaceDisk for typed positions. A drag is one step.
//
// While dragging, ApplyLayout(commit: false) updates the parameters and the inset
// re-traces at once (cheap); the render follows on release (commit: true), since a
// full render cannot keep up with the pointer. Every edit obeys BilliardLayout.CanPlace.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using FracturingFog.Input;
using FracturingFog.Models;
using global::Avalonia.Threading;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

public sealed class BilliardRayInsetViewModel : ViewModelBase
{
    /// <summary>Most pinned rays kept; pinning another drops the oldest.</summary>
    public const int MaxPins = 4;

    /// <summary>Host: trace the launch under pointer (x, y) of a client (w, h); null when
    /// the active type is not the chaotic billiard.</summary>
    public Func<double, double, double, double, BilliardRayPath?>? TraceAtPointer { get; set; }

    /// <summary>Host: trace the launch at a plane point; null when not the billiard.</summary>
    public Func<double, double, BilliardRayPath?>? TraceAtPlane { get; set; }

    /// <summary>Host: the current real-space scene; null when not the billiard.</summary>
    public Func<BilliardInsetScene?>? GetScene { get; set; }

    /// <summary>Host (#1504): make <c>disks</c> the Custom layout. <c>commit</c> false while a
    /// drag is in progress (parameters only), true when the edit is done (re-render and
    /// refresh the params panel).</summary>
    public Action<IReadOnlyList<BilliardDisk>, bool>? ApplyLayout { get; set; }

    /// <summary>Host (#1528): the layout as stored, for undo; null = this editor has no undo.</summary>
    public Func<BilliardLayoutState>? GetLayout { get; set; }

    /// <summary>Host (#1528): put a stored layout back (re-render, refresh the params panel).</summary>
    public Action<BilliardLayoutState>? SetLayout { get; set; }

    /// <summary>Host (#1528): the edited parameter set's history.</summary>
    public Func<BilliardLayoutHistory>? History { get; set; }

    private readonly BilliardSnapGrid _snap;

    public BilliardRayInsetViewModel() : this(BilliardSnapGrid.Shared) { }

    public BilliardRayInsetViewModel(BilliardSnapGrid snap)
    {
        _snap = snap;
        // Weak: the shared grid outlives the Params forms.
        var me = new WeakReference<BilliardRayInsetViewModel>(this);
        void OnSnap(object? sender, EventArgs e)
        {
            if (me.TryGetTarget(out var vm)) vm.SnapChanged();
            else snap.Changed -= OnSnap;
        }
        snap.Changed += OnSnap;
    }

    private void SnapChanged()
    {
        this.RaisePropertyChanged(nameof(SnapToGrid));
        this.RaisePropertyChanged(nameof(GridStep));
        InsetChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>#1528 — dragged and added disks go to multiples of <see cref="GridStep"/>.</summary>
    public bool SnapToGrid { get => _snap.Enabled; set => _snap.Enabled = value; }
    public double GridStep { get => _snap.Step; set => _snap.Step = value; }

    public bool CanUndo => !IsDragging && GetLayout != null && History?.Invoke().CanUndo(GetLayout()) == true;
    public bool CanRedo => !IsDragging && GetLayout != null && History?.Invoke().CanRedo(GetLayout()) == true;

    // Methods, not commands: the buttons bind to them and follow CanUndo / CanRedo.
    public bool Undo() => Step(undo: true);
    public bool Redo() => Step(undo: false);

    private bool Step(bool undo)
    {
        if (IsDragging || GetLayout == null || SetLayout == null || History?.Invoke() is not { } h) return false;
        if ((undo ? h.Undo(GetLayout()) : h.Redo(GetLayout())) is not { } to) return false;
        SetLayout(to);
        Refresh();
        return true;
    }

    // Run an edit and note it.
    private void Recorded(BilliardLayoutState? before, string? mergeKey = null)
    {
        if (before is { } b && GetLayout != null) History?.Invoke().Record(b, GetLayout(), mergeKey);
    }

    /// <summary>#1528 — the disks in the order they are stored. (The scene sorts them by angle, so there
    /// a disk's number changes as it moves.) A layout that is not Custom yet: the scene's order.</summary>
    public IReadOnlyList<BilliardDisk> LayoutDisks
    {
        get
        {
            if (Scene == null) return Array.Empty<BilliardDisk>();
            if (GetLayout?.Invoke() is { Geometry: BilliardGeometry.Custom } s)
            {
                var stored = BilliardLayout.ParseCustomDisks(s.Disks);
                if (stored.Count == Scene.Disks.Count) return stored;
            }
            return Scene.Disks;
        }
    }

    // The stored disks to edit, and the place in them of a disk of the scene.
    private List<BilliardDisk> ForEdit(ref int sceneIndex)
    {
        var disks = LayoutDisks.ToList();
        int i = disks.IndexOf(Scene!.Disks[sceneIndex]);
        if (i < 0) return Scene.Disks.ToList();
        sceneIndex = i;
        return disks;
    }

    /// <summary>#1528 — set disk <paramref name="index"/> of <see cref="LayoutDisks"/> to typed values. Null when done, else the
    /// layout rule they break (nothing is changed then).</summary>
    public string? ReplaceDisk(int index, BilliardDisk disk)
    {
        var disks = LayoutDisks.ToList();
        if (index < 0 || index >= disks.Count) return "This disk is gone.";
        if (disks[index] == disk) return null;
        if (BilliardLayout.WhyNot(disks, index, disk) is { } why) return why;
        disks[index] = disk;
        return Commit(disks) ? null : "The layout can't be edited here.";
    }

    /// <summary>Host (#1504): radius for a newly added disk (the panel's disk radius).</summary>
    public Func<double>? NewDiskRadius { get; set; }

    /// <summary>Host (#1506): false when the render's pixels are not launches (Billiard
    /// Rays), so hover and pins do not apply; the inset still shows and edits the scene.</summary>
    public Func<bool>? CanTracePointer { get; set; }

    /// <summary>Host (#1523), Billiard Rays: the look-up of the rays through the pixel under pointer
    /// (x, y) of a client (w, h), ready to run on any thread; null when the view shows no flat frame.</summary>
    public Func<double, double, double, double, Func<BilliardPixelRays?>?>? PrepareRays { get; set; }

    /// <summary>Host (#1523): trace a pinned set's launches again (mirrors or theme changed).</summary>
    public Func<BilliardPixelRays, BilliardPixelRays?>? RetraceRays { get; set; }

    /// <summary>#1523 — runs a look-up and hands its result back on the UI thread. Tests replace it.</summary>
    public Action<Func<BilliardPixelRays?>, Action<BilliardPixelRays?>> RunLookup { get; set; } = static (work, done) =>
        Task.Run(() => { var r = Safe(work); Dispatcher.UIThread.Post(() => done(r)); });

    // A look-up that fails (a layout changed under it) shows nothing.
    private static BilliardPixelRays? Safe(Func<BilliardPixelRays?> work)
    {
        try { return work(); }
        catch (Exception) { return null; }
    }

    /// <summary>Rays listed as text under the drawing (#1523).</summary>
    public const int MaxListed = 6;

    public const string RaysHintText = "Hover to see the rays through a pixel. Ctrl+click pins.";
    public const string RaysNoneText = "no ray passes through this pixel";
    public const string RaysNotFlatText = "Turn Relief 3D off to look up rays by hovering.";

    private readonly List<BilliardPixelRays> _rayPins = new();
    private bool _lookupRunning, _lookupAgain, _raysNotFlat;

    /// <summary>#1523 — true on Billiard Rays, where a pixel shows rays instead of a launch.</summary>
    public bool ShowsRays => PrepareRays != null && CanTracePointer?.Invoke() == false;

    /// <summary>#1523 — the rays through the pixel under the pointer.</summary>
    public BilliardPixelRays? HoverRays { get; private set; }

    /// <summary>#1523 — the pinned sets, oldest first.</summary>
    public IReadOnlyList<BilliardPixelRays> RayPins => _rayPins;

    private void LookUpRays()
    {
        if (_lastHover is not { } e) return;
        if (_lookupRunning) { _lookupAgain = true; return; }
        var work = PrepareRays!(e.X, e.Y, e.ClientWidth, e.ClientHeight);
        _raysNotFlat = work == null;
        if (work == null) { HoverRays = null; Publish(); return; }
        _lookupRunning = true;
        RunLookup(work, r =>
        {
            _lookupRunning = false;
            HoverRays = ShowsRays ? r : null;
            Publish();
            if (!_lookupAgain) return;
            _lookupAgain = false;
            if (ShowsRays) LookUpRays();
        });
    }

    private bool PinRays(PointerInput e)
    {
        var work = PrepareRays!(e.X, e.Y, e.ClientWidth, e.ClientHeight);
        if (work == null || Safe(work) is not { Count: > 0 } set) return false;
        if (_rayPins.Count >= MaxPins) _rayPins.RemoveAt(0);
        _rayPins.Add(set);
        Publish();
        return true;
    }

    private static string CountText(BilliardPixelRays set)
        => set.Count + (set.Count == 1 ? " ray" : " rays") + (set.Paths.Count < set.Count ? " (" + set.Paths.Count + " drawn)" : "");

    // The hovered set: count, gates, then MaxListed rays. Always as many lines, so the drawing
    // above keeps its size while the pointer moves.
    private void AddRayLines(List<string> lines)
    {
        lines.Add(_raysNotFlat ? RaysNotFlatText
                : HoverRays == null ? RaysHintText
                : HoverRays.Count == 0 ? "Hover  " + RaysNoneText : "Hover  " + CountText(HoverRays));
        lines.Add(HoverRays is { Gates.Length: > 0 } ? "  " + HoverRays.Gates : " ");
        int n = HoverRays?.Paths.Count ?? 0, shown = Math.Min(n, MaxListed);
        for (int i = 0; i < MaxListed; i++)
            lines.Add(i < shown ? "  " + HoverRays!.Paths[shown == 1 ? 0 : i * (n - 1) / (shown - 1)].Summary : " ");
    }

    public const string LayoutOnlyText = "Billiard Rays draws every ray in the render; edit the disks here.";

    /// <summary>Radius change per wheel notch (#1504).</summary>
    public const double WheelRadiusStep = 1.05;

    /// <summary>Shown in the inset under the drawing.</summary>
    public const string EditHintText = "Drag a disk to move it, wheel to resize, double-click to add, right-click to remove. Ctrl+Z undoes, Ctrl+Y redoes.";

    private List<BilliardDisk>? _layout;   // working copy during a drag
    private int _dragIndex = -1;
    private double _dragDx, _dragDy;
    private bool _dragMoved;
    private BilliardLayoutState? _dragBefore;

    /// <summary>True while a disk is being dragged.</summary>
    public bool IsDragging => _dragIndex >= 0;

    /// <summary>Raised after anything the inset draws changed. (Not "Changed":
    /// ReactiveObject already has that, for property-change notifications.)</summary>
    public event EventHandler? InsetChanged;

    private readonly List<(double X, double Y)> _pinPlanes = new();
    private readonly List<BilliardRayPath> _pins = new();
    private PointerInput? _lastHover;

    public BilliardInsetScene? Scene { get; private set; }
    public BilliardRayPath? Hover { get; private set; }
    public IReadOnlyList<BilliardRayPath> Pins => _pins;

    private string _status = HintText;
    /// <summary>Text under the drawing: one line per pinned ray, then the hovered ray.</summary>
    public string Status
    {
        get => _status;
        private set => this.RaiseAndSetIfChanged(ref _status, value);
    }

    public const string HintText = "Hover the render to trace a ray. Ctrl+click to pin it.";
    public const string WrongTypeText = "The ray-path inset works with Chaotic Billiard (Scatter) and Billiard Rays.";

    /// <summary>Pin letters, in pin order.</summary>
    public static string PinLabel(int i) => ((char)('A' + i)).ToString();

    /// <summary>Pointer moved over the render with no button held.</summary>
    public void OnHover(PointerInput e)
    {
        _lastHover = e;
        if (ShowsRays) { LookUpRays(); return; }
        Hover = TraceAtPointer?.Invoke(e.X, e.Y, e.ClientWidth, e.ClientHeight);
        Publish();
    }

    /// <summary>Ctrl+click: pin the ray under the pointer. Returns true when a ray was
    /// pinned (the press is consumed, so it does not start a pan).</summary>
    public bool Pin(PointerInput e)
    {
        if (ShowsRays) return PinRays(e);
        var path = TraceAtPointer?.Invoke(e.X, e.Y, e.ClientWidth, e.ClientHeight);
        if (path == null) return false;
        if (_pins.Count >= MaxPins)
        {
            _pins.RemoveAt(0);
            _pinPlanes.RemoveAt(0);
        }
        _pins.Add(path);
        _pinPlanes.Add((path.PlaneX, path.PlaneY));
        Publish();
        return true;
    }

    public void ClearPins()
    {
        _pins.Clear();
        _pinPlanes.Clear();
        _rayPins.Clear();
        Publish();
    }

    /// <summary>Re-trace after a frame: the parameters, theme or view may have changed.
    /// Pins re-trace at their plane points; the hover re-traces under the last pointer
    /// position (the view under it may have moved).</summary>
    public void Refresh()
    {
        Scene = GetScene?.Invoke();
        if (Scene == null)
        {
            Hover = null;
            HoverRays = null;
        }
        else if (ShowsRays)
        {
            Hover = null;
            for (int i = 0; i < _rayPins.Count; i++)
                if (RetraceRays?.Invoke(_rayPins[i]) is { } again) _rayPins[i] = again;
            Publish();
            LookUpRays();
            return;
        }
        else
        {
            HoverRays = null;
            for (int i = 0; i < _pins.Count; i++)
            {
                var p = TraceAtPlane?.Invoke(_pinPlanes[i].X, _pinPlanes[i].Y);
                if (p != null) _pins[i] = p;
            }
            if (_lastHover is { } h)
                Hover = TraceAtPointer?.Invoke(h.X, h.Y, h.ClientWidth, h.ClientHeight);
        }
        Publish();
    }

    /// <summary>Index into <see cref="Scene"/>.Disks of the disk under world point (x, y), or -1.
    /// Overlapping hits go to the disk whose centre is nearest.</summary>
    public int HitDisk(double x, double y)
    {
        var disks = Scene?.Disks;
        if (disks == null) return -1;
        int best = -1;
        double bestD = double.PositiveInfinity;
        for (int i = 0; i < disks.Count; i++)
        {
            double d = Math.Sqrt((x - disks[i].X) * (x - disks[i].X) + (y - disks[i].Y) * (y - disks[i].Y));
            if (d <= disks[i].R && d < bestD) { best = i; bestD = d; }
        }
        return best;
    }

    /// <summary>Press at world point (x, y): starts dragging the disk there. False when
    /// there is no disk under the point (or no billiard).</summary>
    public bool BeginDrag(double x, double y)
    {
        int i = HitDisk(x, y);
        if (i < 0) return false;
        _layout = ForEdit(ref i);
        _dragIndex = i;
        _dragDx = _layout[i].X - x;
        _dragDy = _layout[i].Y - y;
        _dragMoved = false;
        _dragBefore = GetLayout?.Invoke();
        return true;
    }

    /// <summary>Pointer moved to world point (x, y) while dragging. A position that would break
    /// the layout rules is skipped (the disk stays at its last valid position).</summary>
    public void DragTo(double x, double y)
    {
        if (_layout == null || _dragIndex < 0) return;
        var d = _layout[_dragIndex];
        var moved = new BilliardDisk(_snap.Snap(x + _dragDx), _snap.Snap(y + _dragDy), d.R);
        if (_snap.Enabled && moved == d) return;
        if (!BilliardLayout.CanPlace(_layout, _dragIndex, moved)) return;
        _layout[_dragIndex] = moved;
        _dragMoved = true;
        ApplyLayout?.Invoke(_layout, false);
        Refresh();
    }

    /// <summary>Pointer released: commits the drag (a click without a move changes nothing).</summary>
    public void EndDrag()
    {
        if (_layout != null && _dragMoved)
        {
            ApplyLayout?.Invoke(_layout, true);
            Recorded(_dragBefore);
        }
        bool moved = _dragMoved;
        _layout = null;
        _dragIndex = -1;
        _dragMoved = false;
        _dragBefore = null;
        if (moved) Refresh();
    }

    /// <summary>Wheel over world point (x, y): scale the disk there by
    /// <see cref="WheelRadiusStep"/> per notch. False when nothing changed.</summary>
    public bool ResizeAt(double x, double y, double notches)
    {
        int i = HitDisk(x, y);
        if (i < 0 || notches == 0) return false;
        var disks = ForEdit(ref i);
        double r = Math.Clamp(disks[i].R * Math.Pow(WheelRadiusStep, notches), BilliardLayout.MinRadius, BilliardLayout.MaxRadius);
        var resized = disks[i] with { R = r };
        if (r == disks[i].R || !BilliardLayout.CanPlace(disks, i, resized)) return false;
        disks[i] = resized;
        return Commit(disks, "resize " + i);
    }

    /// <summary>Double-click at world point (x, y) on empty space: add a disk there.</summary>
    public bool AddAt(double x, double y)
    {
        var scene = Scene;
        if (scene == null || HitDisk(x, y) >= 0 || scene.Disks.Count >= BilliardLayout.MaxDisks) return false;
        var disks = LayoutDisks.ToList();
        double r = Math.Clamp(NewDiskRadius?.Invoke() ?? 0.5, BilliardLayout.MinRadius, BilliardLayout.MaxRadius);
        var added = new BilliardDisk(_snap.Snap(x), _snap.Snap(y), r);
        if (!BilliardLayout.CanPlace(disks, disks.Count, added)) return false;
        disks.Add(added);
        return Commit(disks);
    }

    /// <summary>Right-click at world point (x, y): remove the disk there (the last disk stays).</summary>
    public bool RemoveAt(double x, double y)
    {
        int i = HitDisk(x, y);
        if (i < 0 || Scene!.Disks.Count <= 1) return false;
        var disks = ForEdit(ref i);
        disks.RemoveAt(i);
        return Commit(disks);
    }

    private bool Commit(List<BilliardDisk> disks, string? mergeKey = null)
    {
        if (ApplyLayout == null) return false;
        var before = GetLayout?.Invoke();
        ApplyLayout(disks, true);
        Recorded(before, mergeKey);
        Refresh();
        return true;
    }

    private void Publish()
    {
        if (Scene == null)
        {
            Status = WrongTypeText;
        }
        else if (ShowsRays)
        {
            var lines = new List<string>(_rayPins.Count + MaxListed + 1);
            for (int i = 0; i < _rayPins.Count; i++) lines.Add(PinLabel(i) + "  " + CountText(_rayPins[i]) + ": " + _rayPins[i].Gates);
            AddRayLines(lines);
            Status = string.Join(Environment.NewLine, lines);
        }
        else
        {
            var lines = new List<string>(_pins.Count + 1);
            for (int i = 0; i < _pins.Count; i++) lines.Add(PinLabel(i) + "  " + _pins[i].Summary);
            lines.Add(Hover != null ? "Hover  " + Hover.Summary
                      : CanTracePointer?.Invoke() == false ? LayoutOnlyText : HintText);
            Status = string.Join(Environment.NewLine, lines);
        }
        this.RaisePropertyChanged(nameof(CanUndo));
        this.RaisePropertyChanged(nameof(CanRedo));
        InsetChanged?.Invoke(this, EventArgs.Empty);
    }
}
