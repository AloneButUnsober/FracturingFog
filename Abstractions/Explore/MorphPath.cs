// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Explore/MorphPath.cs
//
// #1438 — a Julia morph path as data: the view before the first step, then the view of each
// morph layer (JuliaMorph.cs, #1189, has the method and its sources). The Finder keeps the
// session's path in this form, a region can save it (FractalRegion.MorphPath: its presence is
// what makes a region a Julia morph), the camera path editor imports it as keys, and
// MorphFlight turns it into the Julia morph video motion.
//
// The flight. A plain zoom into a morph's last view keeps that view's centre in the middle all
// the way down, so the layers above it go past off-centre. The flight visits the layers
// themselves: start view -> layer 1 -> layer 2 ..., each segment the 2D camera track's blend
// (View2DTrack, #2188: one fixed screen point per segment, so it reads as one zoom), and it
// slows down at every layer so the picture there can be seen. Time per segment is its share of
// the whole depth (a constant zoom rate between layers). Pure function of the progress
// e in [0, 1], shared by the live video engine and --batch.
//
// NB: System.Math is spelled through an alias — FracturingFog.Abstractions.Math shadows it.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

using FracturingFog.Abstractions.Animation;
using FracturingFog.Render;
using FracturingFog.ViewState;

using SMath = System.Math;

namespace FracturingFog.Abstractions.Explore;

/// <summary>#1438 — one view of a Julia morph path: the start view (<see cref="Period"/> 0) or a layer.</summary>
public sealed class MorphPathStep
{
    /// <summary>The period of the minibrot this layer steps toward; 0 for the start view.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Period { get; set; }

    /// <summary>The centre's real part as decimal text (every digit the depth needs).</summary>
    public string CenterX { get; set; } = "0";

    /// <summary>The centre's imaginary part as decimal text.</summary>
    public string CenterY { get; set; } = "0";

    /// <summary>log10 of the view zoom.</summary>
    public double ZoomLog10 { get; set; }

    /// <summary>The view's turn in degrees.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double RotationDeg { get; set; }

    /// <summary>The iterations the layer was first rendered with; 0 = the quality tier's own count.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Iterations { get; set; }

    public MorphPathStep Clone() => (MorphPathStep)MemberwiseClone();

    /// <summary>The live view as a step.</summary>
    public static MorphPathStep FromView(FractalViewState view, int period, int iterations)
    {
        var k = View2DTrack.KeyFromView(view, 0.0);
        return new MorphPathStep
        {
            Period = period, Iterations = SMath.Max(0, iterations),
            CenterX = k.CenterX, CenterY = k.CenterY, ZoomLog10 = k.ZoomLog10, RotationDeg = k.RotationDeg,
        };
    }

    /// <summary>The step as a 2D camera key.</summary>
    public View2DKey ToKey() => new() { CenterX = CenterX, CenterY = CenterY, ZoomLog10 = ZoomLog10, RotationDeg = RotationDeg };

    /// <summary>The step's line in a list: "Start view · zoom 1E+03" or "2. period 34 → zoom 1.2E+09".</summary>
    public string Describe(int index)
    {
        string z = ZoomLog.Format(ZoomLog.FromLog10(ZoomLog10), ZoomLog10, 4);
        return index == 0 ? $"Start view, zoom {z}" : $"{index}. period {Period} → zoom {z}";
    }
}

/// <summary>#1438 — helpers on a path (a list of <see cref="MorphPathStep"/>).</summary>
public static class MorphPath
{
    /// <summary>The most steps read from a file (a hand-made path is a few dozen at most).</summary>
    public const int MaxSteps = 1000;

    /// <summary>True for a path that can be shown and flown: a start view and at least one layer,
    /// every centre readable and every zoom finite.</summary>
    public static bool IsUsable(IReadOnlyList<MorphPathStep>? path)
    {
        if (path == null || path.Count < 2 || path.Count > MaxSteps) return false;
        foreach (var s in path)
            if (s == null || !double.IsFinite(s.ZoomLog10) || !View2DTrack.TryCentre(s.ToKey(), out _)) return false;
        return true;
    }

    /// <summary>A deep copy, or null for no path.</summary>
    public static List<MorphPathStep>? Clone(IReadOnlyList<MorphPathStep>? path)
    {
        if (path == null) return null;
        var copy = new List<MorphPathStep>(path.Count);
        foreach (var s in path) copy.Add(s.Clone());
        return copy;
    }

    /// <summary>The path as 2D camera keys (untimed), for the camera path editor (#2193).</summary>
    public static List<View2DKey> Keys(IReadOnlyList<MorphPathStep> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var keys = new List<View2DKey>(path.Count);
        foreach (var s in path) keys.Add(s.ToKey());
        return keys;
    }

    /// <summary>The index of the step whose view this is, or -1: the same zoom, and the centre
    /// within a thousandth of a screen.</summary>
    public static int IndexOfView(IReadOnlyList<MorphPathStep>? path, FractalViewState view)
    {
        ArgumentNullException.ThrowIfNull(view);
        if (path == null) return -1;
        View2DKey? here = null;
        for (int i = path.Count - 1; i >= 0; i--)
        {
            var s = path[i];
            if (SMath.Abs(s.ZoomLog10 - view.ZoomLog10) > 1e-6) continue;
            here ??= View2DTrack.KeyFromView(view, 0.0);
            if (SameCentre(s.ToKey(), here)) return i;
        }
        return -1;
    }

    internal static bool SameCentre(View2DKey a, View2DKey b)
    {
        if (!View2DTrack.TryCentre(a, out var ca) || !View2DTrack.TryCentre(b, out var cb)) return false;
        var (dx, dy) = ZoomPathEditing.Offset(ca, cb, SMath.Max(a.ZoomLog10, b.ZoomLog10));
        return SMath.Abs(dx) < 1e-3 && SMath.Abs(dy) < 1e-3;
    }
}

/// <summary>#1438 — the Julia morph video motion: a flight through a path's layers.</summary>
public sealed class MorphFlight
{
    private readonly View2DTrack _track;

    private MorphFlight(View2DTrack track, int layers, int skipped, int iterations)
    {
        _track = track; Layers = layers; SkippedLayers = skipped; Iterations = iterations;
    }

    /// <summary>Morph layers flown to (the start view not counted).</summary>
    public int Layers { get; }

    /// <summary>Layers left out because they lie past the depth limit given to <see cref="Build"/>.</summary>
    public int SkippedLayers { get; }

    /// <summary>The most iterations any flown layer was rendered with (0 = none recorded).</summary>
    public int Iterations { get; }

    /// <summary>log10 of the deepest zoom flown to.</summary>
    public double EndZoomLog10 => _track.Keys[^1].ZoomLog10;

    /// <summary>log10 of the zoom the flight starts at.</summary>
    public double StartZoomLog10 => _track.Keys[0].ZoomLog10;

    /// <summary>
    /// The flight along <paramref name="path"/>, or null when the path is not usable or has no
    /// layer within <paramref name="maxZoomLog10"/>.
    /// </summary>
    /// <param name="opening">The view the video opens with (the classic full view); left out when the
    /// path's own start view is not deeper than it.</param>
    /// <param name="closing">The view the region was saved in; flown to last when it is deeper than
    /// the last layer (the user zoomed on after the morph).</param>
    public static MorphFlight? Build(IReadOnlyList<MorphPathStep>? path, View2DKey? opening = null,
                                     View2DKey? closing = null, double maxZoomLog10 = double.PositiveInfinity)
    {
        if (!MorphPath.IsUsable(path)) return null;
        var keys = new List<View2DKey>();
        int layers = 0, iterations = 0;
        for (int i = 0; i < path!.Count; i++)
        {
            var s = path[i];
            if (s.ZoomLog10 > maxZoomLog10) break;   // each layer is deeper than the one before
            keys.Add(s.ToKey());
            iterations = SMath.Max(iterations, s.Iterations);
            if (i > 0) layers++;
        }
        if (layers == 0) return null;
        int skipped = path.Count - 1 - layers;
        if (opening != null && keys[0].ZoomLog10 > opening.ZoomLog10 + 0.02) keys.Insert(0, opening.Clone());
        if (closing != null && skipped == 0 && closing.ZoomLog10 <= maxZoomLog10
            && closing.ZoomLog10 > keys[^1].ZoomLog10 + 1e-6 && View2DTrack.TryCentre(closing, out _))
            keys.Add(closing.Clone());

        // Time in proportion to depth, with a floor so a step that hardly zooms is still seen.
        double depth = 0;
        for (int i = 1; i < keys.Count; i++) depth += SMath.Abs(keys[i].ZoomLog10 - keys[i - 1].ZoomLog10);
        double floor = SMath.Max(1e-6, 0.25 * depth / (keys.Count - 1));
        double t = 0;
        var track = new View2DTrack { Interpolation = CameraInterpolation.Linear };
        for (int i = 0; i < keys.Count; i++)
        {
            if (i > 0) t += SMath.Max(floor, SMath.Abs(keys[i].ZoomLog10 - keys[i - 1].ZoomLog10));
            keys[i].Time = t;
            keys[i].RotationDeg = 0;                 // videos render the plane level
            keys[i].Ease = CameraEase.EaseInOut;     // rest at each layer
            track.Keys.Add(keys[i]);
        }
        return new MorphFlight(track, layers, skipped, iterations);
    }

    /// <summary>The view at progress <paramref name="e"/> (0 = the start, 1 = the last layer).</summary>
    public View2DPose PoseAt(double e) => _track.Evaluate(SMath.Clamp(double.IsFinite(e) ? e : 0.0, 0.0, 1.0) * _track.Duration);

    /// <summary>The progress at which the flight reaches its <paramref name="key"/>th view.</summary>
    public double ProgressOf(int key) => _track.Keys[key].Time / _track.Duration;

    /// <summary>Views on the flight (start, layers, and the opening / closing views where used).</summary>
    public int ViewCount => _track.Keys.Count;
}
