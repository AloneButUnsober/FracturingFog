// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/MathPlaneStudioEdit.cs
//
// #2087 (Math Studio) — the edits behind the redesigned Objects tab, UI-free like
// MathPlaneSceneEdit:
//
//   * Fields(o): the property card, one number per box (a vector's dx, dy, x0, y0;
//     a segment's ends; a polyline's vertices; a curve's domain). Get / Set read
//     and write one of them; the result is an ordinary MathPlaneObject, so the
//     caller serialises it to the same scene text (--param MathPlaneScene) as before.
//   * Move (drag-to-reorder), Duplicate, AddVertex / RemoveVertex, SetDomain,
//     SetCurveKind (switching kind keeps the expression text) and Bounds (Fit scene).

using System;
using System.Collections.Generic;
using System.Linq;

namespace FracturingFog.Models
{
    /// <summary>One number on the property card. <see cref="Index"/> is the slot in
    /// the object's full coordinate list (a vector's tail is slots 2, 3 even when it
    /// starts at the origin and stores only dx, dy).</summary>
    public sealed record MathPlaneField(string Group, string Label, int Index, string Hint = "");

    /// <summary>#2087 — a live check of one expression box: <see cref="Ok"/>, else the
    /// parser's message, the span it points at in the expression (length 0 when it
    /// names no place) and the Did-you-mean replacement for that span, if any.</summary>
    public sealed record MathPlaneExprCheck(bool Ok, string? Message, int Start = 0, int Length = 0, string? Fix = null);

    /// <summary>#2087 — an Examples ▾ entry: the starter expression a "+ kind" button adds.</summary>
    public sealed record MathPlaneExprExample(string Label, MathPlaneObjectKind Kind, MathPlaneCurveKind CurveKind, IReadOnlyList<string> Sources);

    public static class MathPlaneStudioEdit
    {
        // ── Expressions ──

        /// <summary>The variables an expression of this kind may read (the scene parser's rule).</summary>
        public static string[] AllowedVariables(MathPlaneObjectKind kind, MathPlaneCurveKind curve)
            => kind == MathPlaneObjectKind.Region ? new[] { "x", "y" } : curve switch
            {
                MathPlaneCurveKind.Explicit => new[] { "x" },
                MathPlaneCurveKind.Parametric => new[] { "t" },
                MathPlaneCurveKind.Implicit => new[] { "x", "y" },
                _ => new[] { "theta" },
            };

        /// <summary>Check <paramref name="source"/> as the scene parser would for an object of
        /// this kind: the plot-language parse (with its Did-you-mean, #1101), then the
        /// variables it may read.</summary>
        public static MathPlaneExprCheck CheckExpression(string? source, MathPlaneObjectKind kind, MathPlaneCurveKind curve)
        {
            string src = source ?? "";
            if (src.Contains('"')) return new(false, "an expression cannot contain a double quote", src.IndexOf('"'), 1);
            if (!PlotExpression.TryParse(src, out _, out string? err))
            {
                bool at = EquationErrorSpan.TryLocate(src, err, out int start, out int len);
                return new(false, err, at ? start : 0, at ? len : 0, at ? EquationErrorSpan.DidYouMean(err) : null);
            }
            string what = kind == MathPlaneObjectKind.Region ? "a region" : $"a {curve.ToString().ToLowerInvariant()} curve";
            if (!MathPlaneScene.TryExpression("\"" + src + "\"", AllowedVariables(kind, curve), what, out _, out string msg))
                return new(false, msg);
            return new(true, null);
        }

        /// <summary><paramref name="source"/> with the check's Did-you-mean put in place of
        /// the span it points at, or null when there is no fix.</summary>
        public static string? ApplyFix(string? source, MathPlaneExprCheck check)
        {
            if (source == null || check.Ok || check.Fix == null || check.Length <= 0
                || check.Start < 0 || check.Start + check.Length > source.Length) return null;
            return source[..check.Start] + check.Fix + source[(check.Start + check.Length)..];
        }

        /// <summary>The starter expression of each "+ kind" (the Examples ▾ list), read from
        /// the add edits themselves so the two never drift.</summary>
        public static IReadOnlyList<MathPlaneExprExample> Examples { get; } = BuildExamples();

        private static IReadOnlyList<MathPlaneExprExample> BuildExamples()
        {
            var empty = new MathPlaneScene();
            var list = new List<MathPlaneExprExample>();
            foreach (var (label, k) in new[]
            {
                ("y = f(x)", MathPlaneCurveKind.Explicit), ("Parametric", MathPlaneCurveKind.Parametric),
                ("Polar", MathPlaneCurveKind.Polar), ("F(x, y) = 0", MathPlaneCurveKind.Implicit),
            })
            {
                var o = MathPlaneSceneEdit.AddCurve(empty, k).Scene.Objects[0];
                list.Add(new MathPlaneExprExample(label, MathPlaneObjectKind.Curve, k, o.Expressions));
            }
            var r = MathPlaneSceneEdit.AddRegion(empty).Scene.Objects[0];
            list.Add(new MathPlaneExprExample("Region", MathPlaneObjectKind.Region, MathPlaneCurveKind.Explicit, r.Expressions));
            return list;
        }

        /// <summary>The property card's numbers for <paramref name="o"/>, grouped.</summary>
        public static IReadOnlyList<MathPlaneField> Fields(MathPlaneObject o)
        {
            switch (o.Kind)
            {
                case MathPlaneObjectKind.Point:
                    return new[] { new MathPlaneField("POSITION", "x", 0), new MathPlaneField("POSITION", "y", 1) };
                case MathPlaneObjectKind.Vector:
                    return new[]
                    {
                        new MathPlaneField("TIP", "dx", 0), new MathPlaneField("TIP", "dy", 1),
                        new MathPlaneField("TAIL", "x0", 2, "leave at 0, 0 to start at the origin"),
                        new MathPlaneField("TAIL", "y0", 3, "leave at 0, 0 to start at the origin"),
                    };
                case MathPlaneObjectKind.Segment:
                    return new[]
                    {
                        new MathPlaneField("START", "x1", 0), new MathPlaneField("START", "y1", 1),
                        new MathPlaneField("END", "x2", 2), new MathPlaneField("END", "y2", 3),
                    };
                case MathPlaneObjectKind.Polyline:
                {
                    var list = new List<MathPlaneField>();
                    for (int k = 0; k < o.PointCount; k++)
                    {
                        string g = "VERTEX " + (k + 1);
                        list.Add(new MathPlaneField(g, "x", 2 * k));
                        list.Add(new MathPlaneField(g, "y", 2 * k + 1));
                    }
                    return list;
                }
                case MathPlaneObjectKind.Trajectory:
                    return new[] { new MathPlaneField("LAUNCH", "x", 0), new MathPlaneField("LAUNCH", "y", 1) };
                case MathPlaneObjectKind.Curve when o.Domain != null:
                {
                    string v = o.CurveKind switch
                    {
                        MathPlaneCurveKind.Parametric => "t",
                        MathPlaneCurveKind.Polar => "θ",
                        _ => "x",
                    };
                    return new[]
                    {
                        new MathPlaneField("DOMAIN", v + " min", 0), new MathPlaneField("DOMAIN", v + " max", 1),
                    };
                }
                default:
                    return Array.Empty<MathPlaneField>();
            }
        }

        /// <summary>The value of <paramref name="f"/> on <paramref name="o"/>.</summary>
        public static double Get(MathPlaneObject o, MathPlaneField f)
        {
            if (o.Kind == MathPlaneObjectKind.Vector && f.Index >= 2)
            {
                var (tx, ty) = o.Tail;
                return f.Index == 2 ? tx : ty;
            }
            return f.Index < o.Coords.Count ? o.Coords[f.Index] : 0;
        }

        /// <summary><paramref name="o"/> with <paramref name="f"/> set to <paramref name="value"/>.
        /// A vector whose tail is set to 0, 0 drops its <c>from</c> (it starts at the origin).</summary>
        public static MathPlaneObject Set(MathPlaneObject o, MathPlaneField f, double value)
        {
            if (!double.IsFinite(value)) return o;
            if (o.Kind == MathPlaneObjectKind.Vector)
            {
                var (tx, ty) = o.Tail;
                var full = new[] { o.Coords[0], o.Coords[1], tx, ty };
                full[f.Index] = value;
                bool from = full[2] != 0 || full[3] != 0;
                return o with { Coords = from ? full : new[] { full[0], full[1] }, HasFrom = from };
            }
            var c = o.Coords.ToArray();
            if (f.Index >= c.Length) return o;
            c[f.Index] = value;
            return o with { Coords = c };
        }

        /// <summary>Move object <paramref name="from"/> to place <paramref name="to"/> (draw
        /// order: later is on top). Out-of-range targets are clamped.</summary>
        public static MathPlaneScene Move(MathPlaneScene scene, int from, int to)
        {
            if (from < 0 || from >= scene.Objects.Count) return scene;
            return MathPlaneSceneEdit.Reorder(scene, from, Math.Clamp(to, 0, scene.Objects.Count - 1) - from);
        }

        /// <summary>A copy of object <paramref name="index"/> with a fresh name, drawn just
        /// above it. Returns the scene and the copy's index.</summary>
        public static (MathPlaneScene Scene, int Index) Duplicate(MathPlaneScene scene, int index)
        {
            var o = scene.Objects[index];
            var copy = o with { Name = MathPlaneSceneEdit.FreshName(scene, o.Kind) };
            var list = scene.Objects.ToList();
            list.Insert(index + 1, copy);
            return (scene with { Objects = list }, index + 1);
        }

        /// <summary>A polyline with one more vertex, one step past the last.</summary>
        public static MathPlaneObject AddVertex(MathPlaneObject o)
        {
            if (o.Kind != MathPlaneObjectKind.Polyline || o.PointCount < 1) return o;
            var (x, y) = o.Point(o.PointCount - 1);
            var (px, py) = o.PointCount > 1 ? o.Point(o.PointCount - 2) : (x - 1, y);
            var c = o.Coords.ToList();
            c.Add(x + (x - px)); c.Add(y + (y - py));
            return o with { Coords = c.ToArray() };
        }

        /// <summary>A polyline without vertex <paramref name="k"/>; it keeps at least two.</summary>
        public static MathPlaneObject RemoveVertex(MathPlaneObject o, int k)
        {
            if (o.Kind != MathPlaneObjectKind.Polyline || o.PointCount <= 2 || k < 0 || k >= o.PointCount) return o;
            var c = o.Coords.ToList();
            c.RemoveRange(2 * k, 2);
            return o with { Coords = c.ToArray() };
        }

        /// <summary>The domain a curve gets when one is switched on: x -5..5, θ 0..2π, t 0..2π.</summary>
        public static (double Min, double Max) DefaultDomain(MathPlaneCurveKind kind)
            => kind == MathPlaneCurveKind.Explicit ? (-5, 5) : (0, 2 * Math.PI);

        /// <summary>A curve with its domain on (the default range) or off (empty: the whole
        /// view, or θ 0..2π). A parametric curve always has one; an implicit curve never.</summary>
        public static MathPlaneObject SetDomain(MathPlaneObject o, bool on)
        {
            if (o.Kind != MathPlaneObjectKind.Curve) return o;
            if (o.CurveKind == MathPlaneCurveKind.Parametric) on = true;
            if (o.CurveKind == MathPlaneCurveKind.Implicit) on = false;
            if (on == (o.Domain != null)) return o;
            if (!on) return o with { Coords = Array.Empty<double>() };
            var (a, b) = DefaultDomain(o.CurveKind);
            return o with { Coords = new[] { a, b } };
        }

        /// <summary>Switch a curve's kind, keeping its expression text: the first expression
        /// stays; a parametric curve keeps a second one (or gets y(t) = <c>t</c>); the domain is
        /// kept when the new kind can have one, added when it needs one, dropped otherwise.</summary>
        public static MathPlaneObject SetCurveKind(MathPlaneObject o, MathPlaneCurveKind kind)
        {
            if (o.Kind != MathPlaneObjectKind.Curve || o.CurveKind == kind || kind == MathPlaneCurveKind.Fractal) return o;
            var e = o.Expressions;
            string first = e.Count > 0 ? e[0] : "";
            string[] sources = kind == MathPlaneCurveKind.Parametric
                ? new[] { first, e.Count > 1 ? e[1] : "t" }
                : new[] { first };
            var moved = o with { CurveKind = kind, Sources = sources };
            if (kind == MathPlaneCurveKind.Implicit) return moved with { Coords = Array.Empty<double>() };
            if (kind == MathPlaneCurveKind.Parametric && moved.Domain == null) return SetDomain(moved with { Coords = Array.Empty<double>() }, true);
            return moved;
        }

        /// <summary>The box round every visible point, vector (tail and tip), segment,
        /// polyline and trajectory launch, or null when there are none.</summary>
        public static (double XMin, double XMax, double YMin, double YMax)? Bounds(MathPlaneScene scene)
        {
            double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y0 = double.PositiveInfinity, y1 = double.NegativeInfinity;
            bool any = false;
            foreach (var o in scene.Objects)
            {
                if (!o.Visible) continue;
                int n = o.Kind == MathPlaneObjectKind.Vector ? 2 : MathPlaneSceneEdit.HandleCount(o);
                for (int k = 0; k < n; k++)
                {
                    var (x, y) = MathPlaneSceneEdit.HandlePosition(o, k);
                    if (!double.IsFinite(x) || !double.IsFinite(y)) continue;
                    any = true;
                    x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
                    y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                }
            }
            return any ? (x0, x1, y0, y1) : null;
        }

        /// <summary>The view (world centre, zoom) that shows <paramref name="box"/> with a
        /// margin in a <paramref name="aspect"/> (width / height) render: the long side spans
        /// <see cref="FracturingFog.ViewState.ViewCamera.PlaneExtent"/> / zoom. A box smaller
        /// than 2 units is shown 2 units wide, so a lone point is not zoomed to a dot.</summary>
        public static (double X, double Y, double Zoom) Fit((double XMin, double XMax, double YMin, double YMax) box, double aspect)
        {
            if (!(aspect > 0) || !double.IsFinite(aspect)) aspect = 16.0 / 9.0;
            double w = Math.Max(box.XMax - box.XMin, 0), h = Math.Max(box.YMax - box.YMin, 0);
            // The long side of the render; the short side is long / aspect (landscape) or long * aspect.
            double longSide = aspect >= 1 ? Math.Max(w, h * aspect) : Math.Max(h, w / aspect);
            double span = Math.Max(2.0, longSide * 1.25);
            return ((box.XMin + box.XMax) / 2, (box.YMin + box.YMax) / 2,
                    FracturingFog.ViewState.ViewCamera.PlaneExtent / span);
        }
    }
}
