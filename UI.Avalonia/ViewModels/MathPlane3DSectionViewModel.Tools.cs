// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UI.Avalonia/ViewModels/MathPlane3DSectionViewModel.Tools.cs
//
// #2088 (Math Studio 3D, board 33) — the on-render tools and the Move in control:
//
//   Select    drag a handle (point, vector tip / tail, segment end, polyline vertex);
//             drag on empty space orbits; double-click selects.
//   Orbit     every drag orbits (objects stay put).
//   Point     click places a point; Vector / Segment: press at the start, drag to the
//             end; Polyline: click each vertex (the last one follows the pointer),
//             double-click or Esc finishes; Curve and Surface ▸ (z = f(x, y) or
//             F(x, y, z) = 0) add their starting object centred where you click;
//             Fractal adds a Mandelbulb mesh (a fractal sits at the origin).
//   New positions lie on the plane through the camera target that faces the camera
//   (the plane handles are dragged in); Shift snaps them to the grid.
//
// Move in: View plane | x | y | z. View plane drags in the plane facing you (Alt
// keeps the nearest axis, as before); x, y or z keeps the handle on that axis line.
// F frames the selection; the wheel zooms.

using System;
using System.Collections.Generic;
using System.Linq;
using FracturingFog.Input;
using FracturingFog.Models;
using ReactiveUI;

namespace FracturingFog.UI.Avalonia.ViewModels;

/// <summary>#2088 — the Math Studio 3D render tools.</summary>
public enum MathPlane3DTool { Select, Orbit, Point, Vector, Segment, Polyline, Curve, Surface, Implicit, Fractal }

/// <summary>#2088 — where a dragged handle moves: the plane facing the camera, or one axis line.</summary>
public enum MathPlane3DMoveIn { ViewPlane, X, Y, Z }

/// <summary>#2088 — a button of the 3D tool strip.</summary>
public sealed class MathPlane3DToolItem : ReactiveObject
{
    public MathPlane3DToolItem(MathPlane3DTool tool, string glyph, string tip) { Tool = tool; Glyph = glyph; Tip = tip; }
    public MathPlane3DTool Tool { get; }
    public string Glyph { get; }
    public string Tip { get; }
    private bool _isActive;
    public bool IsActive { get => _isActive; set => this.RaiseAndSetIfChanged(ref _isActive, value); }
}

public sealed partial class MathPlane3DSectionViewModel
{
    /// <summary>The strip's buttons (Surface and Implicit share the Surface ▸ button).</summary>
    public IReadOnlyList<MathPlane3DToolItem> ToolItems { get; } = new[]
    {
        new MathPlane3DToolItem(MathPlane3DTool.Select,   "⇱", "Select (Esc): drag a point, a vector's tip or tail, a segment end or a polyline vertex; drag on empty space orbits"),
        new MathPlane3DToolItem(MathPlane3DTool.Orbit,    "⟲", "Orbit: every drag turns the camera (objects stay put)"),
        new MathPlane3DToolItem(MathPlane3DTool.Point,    "•", "Point: click to place a point"),
        new MathPlane3DToolItem(MathPlane3DTool.Vector,   "↗", "Vector: press at the tail, drag to the tip"),
        new MathPlane3DToolItem(MathPlane3DTool.Segment,  "╱", "Segment: press at one end, drag to the other"),
        new MathPlane3DToolItem(MathPlane3DTool.Polyline, "⌇", "Polyline: click each vertex; double-click or Esc finishes"),
        new MathPlane3DToolItem(MathPlane3DTool.Curve,    "∿", "Curve: click to add a space curve (x(t), y(t), z(t)); starts as a helix"),
    };

    /// <summary>The Move in segmented control's values, in order.</summary>
    public IReadOnlyList<MathPlane3DMoveIn> MoveInChoices { get; } = Enum.GetValues<MathPlane3DMoveIn>();

    private void InitTools() => ToolItems[0].IsActive = true;

    private MathPlane3DTool _tool = MathPlane3DTool.Select;
    private bool _syncingTool;

    /// <summary>The render tool in use.</summary>
    public MathPlane3DTool ActiveTool
    {
        get => _tool;
        set
        {
            if (_tool == value) return;
            FinishPolyline();
            _tool = value;
            foreach (var t in ToolItems) t.IsActive = t.Tool == value;
            _syncingTool = true;
            try { CanvasEditing = value != MathPlane3DTool.Orbit; }
            finally { _syncingTool = false; }
            this.RaisePropertyChanged();
            this.RaisePropertyChanged(nameof(ToolHint));
            this.RaisePropertyChanged(nameof(SurfaceToolActive));
            this.RaisePropertyChanged(nameof(FractalToolActive));
        }
    }

    /// <summary>The Surface ▸ button is lit (z = f(x, y) or the implicit surface).</summary>
    public bool SurfaceToolActive => _tool is MathPlane3DTool.Surface or MathPlane3DTool.Implicit;
    /// <summary>The Fractal button is lit.</summary>
    public bool FractalToolActive => _tool == MathPlane3DTool.Fractal;

    // CanvasEditing (the "Drag objects on the render" box) and the Orbit tool are one switch.
    partial void OnCanvasEditingChanged(bool on)
    {
        if (_syncingTool) return;
        if (!on && _tool != MathPlane3DTool.Orbit) ActiveTool = MathPlane3DTool.Orbit;
        else if (on && _tool == MathPlane3DTool.Orbit) ActiveTool = MathPlane3DTool.Select;
    }

    private MathPlane3DMoveIn _moveIn = MathPlane3DMoveIn.ViewPlane;
    /// <summary>Where a dragged handle moves: the plane facing you, or the x, y or z line.</summary>
    public MathPlane3DMoveIn MoveIn
    {
        get => _moveIn;
        set { this.RaiseAndSetIfChanged(ref _moveIn, value); this.RaisePropertyChanged(nameof(ToolHint)); }
    }

    private const string ViewHints = "F frames the selection · drag on empty space orbits · wheel zooms";

    /// <summary>What the tool does, under the render.</summary>
    public string ToolHint
    {
        get
        {
            string move = _moveIn == MathPlane3DMoveIn.ViewPlane
                ? "handles move in the plane facing you (Alt: nearest axis, Shift: snap)"
                : $"handles move along {_moveIn.ToString().ToLowerInvariant()} only (Shift: snap)";
            if (IsActive && MidScript) return "Mid-script: press Restart (0 s) to edit · " + ViewHints;   // #2217
            string what = _tool switch
            {
                MathPlane3DTool.Orbit => "Orbit: every drag turns the camera",
                MathPlane3DTool.Point => "Point: click to place (Esc: Select)",
                MathPlane3DTool.Vector => "Vector: press at the tail, drag to the tip",
                MathPlane3DTool.Segment => "Segment: press at one end, drag to the other",
                MathPlane3DTool.Polyline => _polyIndex >= 0 ? "Polyline: click the next vertex; double-click or Esc finishes" : "Polyline: click the first vertex",
                MathPlane3DTool.Curve => "Curve: click to add a helix there",
                MathPlane3DTool.Surface => "Surface: click to add z = f(x, y) there",
                MathPlane3DTool.Implicit => "Implicit surface: click to add F(x, y, z) = 0 there",
                MathPlane3DTool.Fractal => "Fractal: click to add a Mandelbulb mesh at the origin (pick the type on the Objects tab)",
                _ => "Select: drag a handle; " + move,
            };
            return what + " · " + ViewHints;
        }
    }

    // ── Creating ──

    private int _createIndex = -1;                       // the vector / segment being drawn
    private (double X, double Y, double Z) _createFrom;
    private int _polyIndex = -1;                         // the polyline being drawn (its last vertex follows the pointer)

    private (double X, double Y, double Z)? PlaneAt(PointerInput e, bool snap)
        => MathPlane3DSceneEdit.DragTo(Camera(e), CurrentMap, (P.MathPlane3DTargetX, P.MathPlane3DTargetY, P.MathPlane3DTargetZ),
                                       e.X + 0.5, e.Y + 0.5, snap);

    private static bool Snap(PointerInput e) => (e.Modifiers & InputModifiers.Shift) != 0;

    /// <summary>A press with a create tool: place (or start) its object. False for Select / Orbit.</summary>
    private bool BeginToolPress(PointerInput e)
    {
        if (_tool is MathPlane3DTool.Select or MathPlane3DTool.Orbit || !Editing) return false;
        if (PlaneAt(e, Snap(e)) is not { } at) return true;
        switch (_tool)
        {
            case MathPlane3DTool.Point:
                AddAt(MathPlane3DSceneEdit.AddKind.Point, at, o => o with { Coords = new[] { at.X, at.Y, at.Z } });
                break;
            case MathPlane3DTool.Vector:
            case MathPlane3DTool.Segment:
                _createFrom = at;
                _createIndex = AddAt(_tool == MathPlane3DTool.Vector ? MathPlane3DSceneEdit.AddKind.Vector : MathPlane3DSceneEdit.AddKind.Segment,
                                     at, o => WithEnds(o, at, Offset(at)));
                break;
            case MathPlane3DTool.Polyline:
                if (_polyIndex < 0 || _polyIndex >= _scene.Objects.Count)
                    _polyIndex = AddAt(MathPlane3DSceneEdit.AddKind.Polyline, at, o => o with { Coords = new[] { at.X, at.Y, at.Z, at.X, at.Y, at.Z } });
                else
                {
                    // Fix the moving vertex here and start the next one.
                    var o = _scene.Objects[_polyIndex];
                    var c = o.Coords.ToList();
                    c[^3] = at.X; c[^2] = at.Y; c[^1] = at.Z;
                    c.AddRange(new[] { at.X, at.Y, at.Z });
                    Commit(MathPlane3DSceneEdit.Replace(_scene, _polyIndex, o with { Coords = c }), _polyIndex);
                }
                this.RaisePropertyChanged(nameof(ToolHint));
                break;
            case MathPlane3DTool.Curve:
                AddAt(MathPlane3DSceneEdit.AddKind.Curve, at, o => CentreOn(o, at));
                ActiveTool = MathPlane3DTool.Select;
                break;
            case MathPlane3DTool.Surface:
                AddAt(MathPlane3DSceneEdit.AddKind.Surface, at, o => CentreOn(o, at));
                ActiveTool = MathPlane3DTool.Select;
                break;
            case MathPlane3DTool.Implicit:
                AddAt(MathPlane3DSceneEdit.AddKind.Implicit, at, o => CentreOn(o, at));
                ActiveTool = MathPlane3DTool.Select;
                break;
            case MathPlane3DTool.Fractal:
                AddAt(MathPlane3DSceneEdit.AddKind.Fractal, at, null);
                ActiveTool = MathPlane3DTool.Select;
                break;
        }
        return true;
    }

    /// <summary>A starting curve / surface moved so it is centred on <paramref name="at"/>
    /// (rounded to 0.01, so the formulas stay short).</summary>
    private static MathPlaneObject CentreOn(MathPlaneObject o, (double X, double Y, double Z) at)
    {
        double R(double v) => Math.Round(v, 2);
        var (x, y, z) = (R(at.X), R(at.Y), R(at.Z));
        if (x == 0 && y == 0 && z == 0) return o;
        string N(double v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        string Plus(string e, double d) => d == 0 ? e : $"{N(d)} + {e}";
        string Minus(string v, double d) => d == 0 ? v : d > 0 ? $"({v} - {N(d)})" : $"({v} + {N(-d)})";
        switch (o.Kind)
        {
            case MathPlaneObjectKind.Curve when o.Expressions.Count == 3:
                return o with { Sources = new[] { Plus(o.Expressions[0], x), Plus(o.Expressions[1], y), Plus(o.Expressions[2], z) } };
            case MathPlaneObjectKind.Surface when o.CurveKind == MathPlaneCurveKind.Implicit:
                return o with
                {
                    Sources = new[] { $"{Minus("x", x)}^2 + {Minus("y", y)}^2 + {Minus("z", z)}^2 - 1" },
                    Coords = new[] { x - 1.5, x + 1.5, y - 1.5, y + 1.5, z - 1.5, z + 1.5 },
                };
            case MathPlaneObjectKind.Surface when o.CurveKind == MathPlaneCurveKind.Explicit && o.Expressions.Count == 1:
                return o with { Sources = new[] { Plus(o.Expressions[0], z) }, Coords = new[] { x - 3, x + 3, y - 3, y + 3 } };
            default:
                return o;
        }
    }

    // A one-unit start so a click without a drag still leaves a visible vector / segment.
    private static (double X, double Y, double Z) Offset((double X, double Y, double Z) a) => (a.X + 1, a.Y, a.Z);

    private static MathPlaneObject WithEnds(MathPlaneObject o, (double X, double Y, double Z) a, (double X, double Y, double Z) b)
        => o.Kind == MathPlaneObjectKind.Vector
            ? o with { Coords = new[] { b.X - a.X, b.Y - a.Y, b.Z - a.Z, a.X, a.Y, a.Z }, HasFrom = true }
            : o with { Coords = new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z } };

    /// <summary>Add a <paramref name="kind"/> at <paramref name="at"/>, optionally reshaped; selects
    /// and returns its index (-1 when the scene would not parse).</summary>
    private int AddAt(MathPlane3DSceneEdit.AddKind kind, (double X, double Y, double Z) at, Func<MathPlaneObject, MathPlaneObject>? shape)
    {
        var (scene, idx) = MathPlane3DSceneEdit.Add(_scene, kind, at, 1);
        if (shape != null) scene = MathPlane3DSceneEdit.Replace(scene, idx, shape(scene.Objects[idx]));
        return Commit(scene, idx) ? idx : -1;
    }

    /// <summary>A move while a vector / segment is being drawn: its end follows the pointer.</summary>
    private bool MoveToolPress(PointerInput e)
    {
        if (_createIndex < 0) return false;
        if (_createIndex >= _scene.Objects.Count) { _createIndex = -1; return false; }
        if (MathPlane3DSceneEdit.DragTo(Camera(e), CurrentMap, _createFrom, e.X + 0.5, e.Y + 0.5, Snap(e)) is { } to && to != _createFrom)
            CommitDrag(MathPlane3DSceneEdit.Replace(_scene, _createIndex, WithEnds(_scene.Objects[_createIndex], _createFrom, to)), _createIndex);
        return true;
    }

    private void EndToolPress(PointerInput e)
    {
        if (_createIndex < 0) return;
        int i = _createIndex;
        _createIndex = -1;
        if (i < _scene.Objects.Count) Commit(_scene, i);   // a full commit: re-parse and refresh the card
    }

    /// <summary>The polyline's moving vertex follows the hover position.</summary>
    private void HoverPolyline(PointerInput e)
    {
        if (_polyIndex < 0 || _polyIndex >= _scene.Objects.Count || PlaneAt(e, Snap(e)) is not { } at) return;
        var o = _scene.Objects[_polyIndex];
        var c = o.Coords.ToArray();
        (c[^3], c[^2], c[^1]) = (at.X, at.Y, at.Z);
        CommitDrag(MathPlane3DSceneEdit.Replace(_scene, _polyIndex, o with { Coords = c }), _polyIndex);
    }

    /// <summary>End the polyline being drawn: drop its moving vertex (and the polyline when
    /// fewer than two vertices were placed). True when one was being drawn.</summary>
    public bool FinishPolyline()
    {
        if (_polyIndex < 0) return false;
        int i = _polyIndex;
        _polyIndex = -1;
        this.RaisePropertyChanged(nameof(ToolHint));
        if (i >= _scene.Objects.Count || !_sceneValid) return true;
        var o = _scene.Objects[i];
        if (o.Coords.Count / 3 <= 2)
        {
            _selectedIndex = -1;
            Commit(MathPlane3DSceneEdit.Remove(_scene, i));
            return true;
        }
        // Drop the moving vertex, and a duplicate the double-click's second press left.
        var c = o.Coords.Take(o.Coords.Count - 3).ToList();
        if (c.Count >= 9 && c[^1] == c[^4] && c[^2] == c[^5] && c[^3] == c[^6]) c.RemoveRange(c.Count - 3, 3);
        Commit(MathPlane3DSceneEdit.Replace(_scene, i, o with { Coords = c }), i);
        return true;
    }

    /// <summary>Esc in the Studio: finish a polyline, else back to Select. True when handled.</summary>
    public bool OnEscape()
    {
        if (FinishPolyline()) return true;
        if (_tool == MathPlane3DTool.Select) return false;
        ActiveTool = MathPlane3DTool.Select;
        return true;
    }
}
