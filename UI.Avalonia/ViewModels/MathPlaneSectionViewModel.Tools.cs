// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/MathPlaneSectionViewModel.Tools.cs
//
// #2087 (Math Studio, board 32) — the tool strip on the render. It replaces the
// "Edit on the render" checkbox:
//
//   Select    drag a handle; a press elsewhere pans; double-click adds a point
//   Pan       every press pans (the old checkbox off)
//   Point     a press adds a point there (drag to place it)
//   Vector    press at the tail, drag to the tip (a click makes a default one)
//   Segment   press at one end, drag to the other
//   Polyline  each press adds a vertex; double-click or Esc ends the line
//
// Curve ▸ and Region add an object straight away (no place to pick). Every tool
// still grabs a handle it is pressed on, Shift snaps to the minor grid, Delete
// removes the selection, and Esc goes back to Select. A floating read-out shows
// the dragged value ("u = (2, 1.5) · |u| 2.5"). The #1698 rule stays: the
// written scene can only be edited at script time 0 s.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reactive;
using FracturingFog.Input;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#2087 — the render tools.</summary>
public enum MathPlaneTool { Select, Pan, Point, Vector, Segment, Polyline }

/// <summary>#2087 — one button of the tool strip.</summary>
public sealed class MathPlaneToolItem : ReactiveObject
{
    public MathPlaneToolItem(MathPlaneTool tool, string glyph, string tip) { Tool = tool; Glyph = glyph; Tip = tip; }
    public MathPlaneTool Tool { get; }
    public string Glyph { get; }
    public string Tip { get; }
    private bool _isActive;
    public bool IsActive { get => _isActive; set => this.RaiseAndSetIfChanged(ref _isActive, value); }
}

public sealed partial class MathPlaneSectionViewModel
{
    /// <summary>The strip's pointer tools, top to bottom.</summary>
    public IReadOnlyList<MathPlaneToolItem> ToolItems { get; } = new[]
    {
        new MathPlaneToolItem(MathPlaneTool.Select,   "⇱", "Select (Esc): drag a point, a vector's tip or tail, a segment end or a polyline vertex; drag elsewhere pans; double-click adds a point"),
        new MathPlaneToolItem(MathPlaneTool.Pan,      "✋", "Pan: every drag moves the view (objects stay put)"),
        new MathPlaneToolItem(MathPlaneTool.Point,    "•", "Point: click to add a point (drag to place it)"),
        new MathPlaneToolItem(MathPlaneTool.Vector,   "↗", "Vector: press at the tail, drag to the tip"),
        new MathPlaneToolItem(MathPlaneTool.Segment,  "╱", "Segment: press at one end, drag to the other"),
        new MathPlaneToolItem(MathPlaneTool.Polyline, "⌇", "Polyline: click each vertex; double-click or Esc ends the line"),
    };

    public ReactiveCommand<MathPlaneTool, Unit> SelectToolCommand { get; private set; } = null!;

    private MathPlaneTool _tool = MathPlaneTool.Select;
    private int? _pendingPolyline;   // the polyline the Polyline tool is adding to
    private int? _creating;          // a vector / segment being dragged out
    private (int W, int H) _lastClient = (1600, 900);

    private void InitTools()
    {
        SelectToolCommand = ReactiveCommand.Create<MathPlaneTool>(t => ActiveTool = t);
        ToolItems[0].IsActive = true;
    }

    /// <summary>The render tool in use.</summary>
    public MathPlaneTool ActiveTool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            FinishPolyline();
            _tool = value;
            foreach (var t in ToolItems) t.IsActive = t.Tool == value;
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(CanvasEditing));
            this.RaisePropertyChanged(nameof(ToolHint));
        }
    }

    /// <summary>The line under the render: the pointer, then what the tool does with keys.</summary>
    public string ToolHint
    {
        get
        {
            string lead = string.IsNullOrEmpty(PointerReadout) ? "" : "pointer " + PointerReadout.Replace("x = ", "(").Replace(", y = ", ", ") + ")  ·  ";
            if (IsActive && HasScript && ScriptTime != 0)
                return lead + "Editing works at 0 s: press Restart (or scrub to the start) to change the scene";
            string tool = _tool switch
            {
                MathPlaneTool.Pan => "Pan: drag moves the view",
                MathPlaneTool.Point => "click adds a point",
                MathPlaneTool.Vector => "drag from tail to tip",
                MathPlaneTool.Segment => "drag from end to end",
                MathPlaneTool.Polyline => _pendingPolyline != null ? "click the next vertex · double-click or Esc ends" : "click the first vertex",
                _ => "drag a handle · double-click adds a point",
            };
            return lead + tool + "  ·  Shift snaps  ·  Del removes  ·  Esc = Select tool";
        }
    }

    // ── Floating read-out of the dragged value ──

    private string? _dragReadout;
    private double _dragX, _dragY;
    /// <summary>The dragged object's value ("u = (2, 1.5) · |u| 2.5"), or null when not dragging.</summary>
    public string? DragReadout { get => _dragReadout; private set => this.RaiseAndSetIfChanged(ref _dragReadout, value); }
    /// <summary>Where to show <see cref="DragReadout"/>: the pointer, as fractions of the render (0..1).</summary>
    public double DragReadoutX { get => _dragX; private set => this.RaiseAndSetIfChanged(ref _dragX, value); }
    public double DragReadoutY { get => _dragY; private set => this.RaiseAndSetIfChanged(ref _dragY, value); }

    /// <summary>The value read-out for a drag: a vector's components and length, a point's
    /// position, a segment's ends and length, a polyline's vertex.</summary>
    public static string DragText(MathPlaneObject o, int handle)
    {
        switch (o.Kind)
        {
            case MathPlaneObjectKind.Vector:
            {
                double dx = o.Coords[0], dy = o.Coords[1];
                string s = $"{o.Name} = ({Num(dx)}, {Num(dy)}) · |{o.Name}| {Num(Math.Sqrt(dx * dx + dy * dy))}";
                if (handle == 1) { var (tx, ty) = o.Tail; s += $" · from ({Num(tx)}, {Num(ty)})"; }
                return s;
            }
            case MathPlaneObjectKind.Segment:
            {
                double dx = o.Coords[2] - o.Coords[0], dy = o.Coords[3] - o.Coords[1];
                var (x, y) = o.Point(handle);
                return $"{o.Name} end {handle + 1} = ({Num(x)}, {Num(y)}) · length {Num(Math.Sqrt(dx * dx + dy * dy))}";
            }
            case MathPlaneObjectKind.Polyline:
            {
                var (x, y) = o.Point(handle);
                return $"{o.Name} vertex {handle + 1} = ({Num(x)}, {Num(y)})";
            }
            default:
            {
                var (x, y) = MathPlaneSceneEdit.HandlePosition(o, handle);
                return $"{o.Name} = ({Num(x)}, {Num(y)})";
            }
        }
    }

    private void ShowDragReadout(PointerInput e, MathPlaneHandle h)
    {
        if (h.ObjectIndex >= _scene.Objects.Count) return;
        DragReadoutX = e.ClientWidth > 0 ? (e.X + 0.5) / e.ClientWidth : 0;
        DragReadoutY = e.ClientHeight > 0 ? (e.Y + 0.5) / e.ClientHeight : 0;
        DragReadout = DragText(_scene.Objects[h.ObjectIndex], h.Point);
    }

    // ── Tool presses (called by OnPointerDown when no handle was hit) ──

    private bool BeginToolPress(PointerInput e)
    {
        if (_tool is MathPlaneTool.Select or MathPlaneTool.Pan) return false;
        if (SceneAt(e) is not { } at) return true;   // singular map: no place to add at, but no pan either
        double x = at.X, y = at.Y;
        switch (_tool)
        {
            case MathPlaneTool.Point:
            {
                var (s, i) = MathPlaneSceneEdit.Add(_scene, MathPlaneObjectKind.Point, x, y);
                Commit(s, i);
                _drag = new MathPlaneHandle(i, 0);
                break;
            }
            case MathPlaneTool.Vector:
            {
                var (s, i) = MathPlaneSceneEdit.Add(_scene, MathPlaneObjectKind.Vector, x, y, NiceSize());
                bool origin = x == 0 && y == 0;
                var o = s.Objects[i] with { Coords = origin ? new[] { 0.0, 0.0 } : new[] { 0.0, 0.0, x, y }, HasFrom = !origin };
                Commit(MathPlaneSceneEdit.Replace(s, i, o), i);
                _drag = new MathPlaneHandle(i, 0);
                _creating = i;
                break;
            }
            case MathPlaneTool.Segment:
            {
                var (s, i) = MathPlaneSceneEdit.Add(_scene, MathPlaneObjectKind.Segment, x, y);
                var o = s.Objects[i] with { Coords = new[] { x, y, x, y } };
                Commit(MathPlaneSceneEdit.Replace(s, i, o), i);
                _drag = new MathPlaneHandle(i, 1);
                _creating = i;
                break;
            }
            case MathPlaneTool.Polyline:
            {
                if (_pendingPolyline is int pi && pi < _scene.Objects.Count && _scene.Objects[pi].Kind == MathPlaneObjectKind.Polyline)
                {
                    var o = _scene.Objects[pi];
                    int n = o.PointCount;
                    var c = o.Coords.ToList();
                    // A first click without a drag leaves the second vertex on the first: move it here.
                    if (n == 2 && c[0] == c[2] && c[1] == c[3]) { c[2] = x; c[3] = y; }
                    else { c.Add(x); c.Add(y); }
                    Commit(MathPlaneSceneEdit.Replace(_scene, pi, o with { Coords = c.ToArray() }), pi);
                    _drag = new MathPlaneHandle(pi, c.Count / 2 - 1);
                }
                else
                {
                    var (s, i) = MathPlaneSceneEdit.Add(_scene, MathPlaneObjectKind.Polyline, x, y);
                    var o = s.Objects[i] with { Coords = new[] { x, y, x, y } };
                    Commit(MathPlaneSceneEdit.Replace(s, i, o), i);
                    _pendingPolyline = i;
                    _drag = new MathPlaneHandle(i, 1);
                }
                break;
            }
        }
        this.RaisePropertyChanged(nameof(ToolHint));
        if (_drag is { } h) ShowDragReadout(e, h);
        return true;
    }

    // A vector or segment clicked without a drag gets a default length, so it is visible.
    private void EndCreate()
    {
        if (_creating is not int i) return;
        _creating = null;
        if (i >= _scene.Objects.Count) return;
        var o = _scene.Objects[i];
        double s = NiceSize();
        if (o.Kind == MathPlaneObjectKind.Vector && o.Coords[0] == 0 && o.Coords[1] == 0)
        {
            var c = o.Coords.ToArray();
            c[0] = s; c[1] = s * 0.5;
            Commit(MathPlaneSceneEdit.Replace(_scene, i, o with { Coords = c }), i);
        }
        else if (o.Kind == MathPlaneObjectKind.Segment && o.Coords[0] == o.Coords[2] && o.Coords[1] == o.Coords[3])
        {
            var c = o.Coords.ToArray();
            c[2] += s; c[3] += s * 0.5;
            Commit(MathPlaneSceneEdit.Replace(_scene, i, o with { Coords = c }), i);
        }
    }

    /// <summary>End the polyline being drawn: a double-click's second press leaves a
    /// repeated last vertex, which is dropped.</summary>
    private void FinishPolyline()
    {
        if (_pendingPolyline is not int pi) return;
        _pendingPolyline = null;
        if (pi < _scene.Objects.Count && _scene.Objects[pi] is { Kind: MathPlaneObjectKind.Polyline } o && o.PointCount > 2)
        {
            var (ax, ay) = o.Point(o.PointCount - 1);
            var (bx, by) = o.Point(o.PointCount - 2);
            if (ax == bx && ay == by)
                Commit(MathPlaneSceneEdit.Replace(_scene, pi, MathPlaneStudioEdit.RemoveVertex(o, o.PointCount - 1)), pi);
        }
        this.RaisePropertyChanged(nameof(ToolHint));
    }

    /// <summary>Esc: end a polyline and go back to the Select tool. True when it changed something.</summary>
    private bool EscapeTool()
    {
        if (_tool == MathPlaneTool.Select && _pendingPolyline == null) return false;
        FinishPolyline();
        ActiveTool = MathPlaneTool.Select;
        return true;
    }

    /// <summary>Esc from the Studio window (Avalonia can swallow Escape's KeyDown on the
    /// render surface, so the window also sends it on KeyUp).</summary>
    public bool OnEscape() => EscapeTool();
}
