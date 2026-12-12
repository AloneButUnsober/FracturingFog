// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/MathPlane3DScript.cs
//
// #2217 — scripted Math Plane 3D scenes: the 2D script (MathPlaneScript, #1695-#1701)
// with 3D actions, evaluated as a pure function of script time s
// (FractalParameters.MathPlane3DScriptTime):
//
//   step DURATION [ease none|in|out|inout] ACTION ARGS...   starts when the previous step ends
//   with [DURATION] [ease ...] ACTION ARGS...               runs alongside the step before it
//
//   wait | show NAME... | hide NAME... | t VALUE | matrix A B C D E F G H I
//   move NAME X Y Z | draw NAME | caption "TEXT" | camera YAW PITCH [DISTANCE]
//
// The timeline, the overlap rule and the eases are the 2D script's own
// (MathPlaneScript.Layout / FindOverlap / Progress, CameraKey.ApplyEase), so a step
// means the same thing in both modes; members are folded in start order, each moving
// its properties from the value an earlier member left (or the written value) to its
// target. The step model follows Manim (Docs/Resources-Bibliography.md#manim); no Manim
// code is used.
//
// 3D specifics:
//   - matrix takes the 3×3 map row by row (M11 M12 M13 M21 ... M33). With the map off
//     the script turns it on, starting from the identity at t = 1, so s = 0 still draws
//     the unmapped scene; with the map off and no matrix member, t steps change nothing.
//   - move drives a point, a vector's tip (the tail stays) or a segment's / polyline's
//     first vertex (the rest follows rigidly).
//   - draw grows a space curve, segment, polyline, vector, orbit or path along its
//     length (an orbit's step dots appear as the line reaches them); it makes the
//     object visible when it begins, so it is meant for objects written `hidden`.
//   - camera turns the orbit camera by YAW degrees about z and PITCH degrees up, and
//     multiplies its distance by DISTANCE (default 1; below 1 moves in), relative to the
//     view the user set; it starts at (0, 0, 1). Angles interpolate linearly and the
//     distance geometrically, so a dolly reads as a steady push. The result is written
//     into the frame's params (theta, phi clamped off the poles as the orbit drag does,
//     distance), so the user can still orbit underneath.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FracturingFog.Render;

namespace FracturingFog.Models
{
    /// <summary>#2217 — the script camera of a Math Plane 3D scene: a turn (degrees about z),
    /// a tilt (degrees up) and a distance factor on top of the user's orbit camera.</summary>
    public readonly record struct MathPlane3DScriptCamera(double Yaw, double Pitch, double Distance)
    {
        public static readonly MathPlane3DScriptCamera Identity = new(0, 0, 1);
        public bool IsIdentity => Yaw == 0 && Pitch == 0 && Distance == 1;
    }

    /// <summary>#2217 — the scene and params at one script time, what the reveals leave for
    /// the drawer (draw fractions, captions; orbit / cobweb / phase are 2D only) and the
    /// script camera (null = identity; already applied to <see cref="Params"/>).</summary>
    public sealed record MathPlane3DScriptState(MathPlane3DScene Scene, FractalParameters Params, double Time, double Duration,
                                                MathPlaneReveal? Reveal = null, MathPlane3DScriptCamera? Camera = null);

    public static class MathPlane3DScript
    {
        /// <summary>The camera's distance factor range.</summary>
        public const double MinCameraDistance = 0.01, MaxCameraDistance = 100;
        /// <summary>The camera's turn / tilt range, degrees.</summary>
        public const double MaxCameraDegrees = 3600;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>The script's duration (0 without steps).</summary>
        public static double Duration(MathPlane3DScene scene)
        {
            MathPlaneScript.Layout(scene.Steps, out double d);
            return d;
        }

        /// <summary>One script member as scene text (the shared 2D form).</summary>
        public static string StepText(MathPlaneStep s) => MathPlaneScene.StepText(s);

        // ── Parse ────────────────────────────────────────────────────────────

        /// <summary><c>step DURATION [ease E] ACTION ...</c> or <c>with [DURATION] [ease E] ACTION ...</c>.</summary>
        internal static bool TryStep(List<(string Text, int Col)> toks, bool with,
                                     out MathPlaneStep? step, out int badTok, out string msg)
        {
            step = null; badTok = 0; msg = "";
            string head = with ? "with" : "step";
            int k = 1;
            double? duration = null;
            if (k < toks.Count && MathPlaneScene.TryNum(toks[k].Text, out double d))
            {
                if (d < 0 || d > MathPlaneScript.MaxStepSeconds)
                { badTok = k; msg = $"a duration is 0 to {MathPlaneScript.MaxStepSeconds.ToString(Inv)} seconds"; return false; }
                duration = d; k++;
            }
            else if (!with)
            { badTok = Math.Min(k, toks.Count - 1); msg = "'step' takes a duration in seconds, then an action, e.g. step 1 show v"; return false; }

            CameraEase? ease = null;
            if (k < toks.Count && toks[k].Text.Equals("ease", StringComparison.OrdinalIgnoreCase))
            {
                string e = k + 1 < toks.Count ? toks[k + 1].Text.ToLowerInvariant() : "";
                ease = e switch
                {
                    "none" => CameraEase.None,
                    "in" => CameraEase.EaseIn,
                    "out" => CameraEase.EaseOut,
                    "inout" => CameraEase.EaseInOut,
                    _ => null,
                };
                if (ease == null) { badTok = Math.Min(k + 1, toks.Count - 1); msg = "'ease' takes none, in, out or inout"; return false; }
                k += 2;
            }

            const string actions = "wait, show, hide, t, matrix, move, draw, caption or camera";
            if (k >= toks.Count) { badTok = toks.Count - 1; msg = $"'{head}' needs an action ({actions})"; return false; }
            string a = toks[k].Text.ToLowerInvariant();
            int actionTok = k++;
            MathPlaneStepAction action;
            var names = new List<string>();
            var values = new List<double>();
            string? text = null;
            bool Numbers(int count, string usage, out int bad, out string why)
            {
                bad = 0; why = "";
                for (int i = 0; i < count; i++, k++)
                {
                    if (k >= toks.Count || !MathPlaneScene.TryNum(toks[k].Text, out double v))
                    { bad = Math.Min(k, toks.Count - 1); why = usage; return false; }
                    values.Add(v);
                }
                return true;
            }
            switch (a)
            {
                case "wait": action = MathPlaneStepAction.Wait; break;
                case "show":
                case "hide":
                    action = a == "show" ? MathPlaneStepAction.Show : MathPlaneStepAction.Hide;
                    while (k < toks.Count && MathPlaneScene.IsName(toks[k].Text)) names.Add(toks[k++].Text);
                    if (names.Count == 0) { badTok = Math.Min(k, toks.Count - 1); msg = $"'{a}' takes one or more object names"; return false; }
                    break;
                case "t":
                    action = MathPlaneStepAction.T;
                    if (!Numbers(1, "'t' takes a value, e.g. t 1", out badTok, out msg)) return false;
                    break;
                case "matrix":
                    action = MathPlaneStepAction.Matrix;
                    if (!Numbers(9, "'matrix' takes nine numbers, row by row: M11 M12 M13 M21 M22 M23 M31 M32 M33", out badTok, out msg)) return false;
                    break;
                case "move":
                    action = MathPlaneStepAction.Move;
                    if (k >= toks.Count || !MathPlaneScene.IsName(toks[k].Text))
                    { badTok = Math.Min(k, toks.Count - 1); msg = "'move' takes an object name, then x y z"; return false; }
                    names.Add(toks[k++].Text);
                    if (!Numbers(3, "'move' takes an object name, then x y z", out badTok, out msg)) return false;
                    break;
                case "draw":
                    action = MathPlaneStepAction.Draw;
                    if (k >= toks.Count || !MathPlaneScene.IsName(toks[k].Text))
                    { badTok = Math.Min(k, toks.Count - 1); msg = "'draw' takes an object name"; return false; }
                    names.Add(toks[k++].Text);
                    break;
                case "caption":
                {
                    action = MathPlaneStepAction.Caption;
                    string q = k < toks.Count ? toks[k].Text : "";
                    if (q.Length < 2 || q[0] != '"' || q[^1] != '"')
                    { badTok = Math.Min(k, toks.Count - 1); msg = "'caption' takes quoted text, e.g. caption \"A quarter turn\" (\"\" fades it out)"; return false; }
                    text = q[1..^1];
                    if (text.Length > MathPlaneScene.MaxCaptionLength)
                    { badTok = k; msg = $"a caption is at most {MathPlaneScene.MaxCaptionLength} characters"; return false; }
                    k++;
                    break;
                }
                case "camera":
                {
                    action = MathPlaneStepAction.Camera;
                    const string usage = "'camera' takes yaw pitch [distance]: degrees about z, degrees up, and a distance factor";
                    int first = k;
                    if (!Numbers(2, usage, out badTok, out msg)) return false;
                    for (int i = 0; i < 2; i++)
                        if (Math.Abs(values[i]) > MaxCameraDegrees)
                        { badTok = first + i; msg = $"the camera's angles are -{MaxCameraDegrees.ToString(Inv)} to {MaxCameraDegrees.ToString(Inv)} degrees"; return false; }
                    if (k < toks.Count && MathPlaneScene.TryNum(toks[k].Text, out double f))
                    {
                        if (!(f >= MinCameraDistance && f <= MaxCameraDistance))
                        { badTok = k; msg = $"the camera's distance factor is {MinCameraDistance.ToString(Inv)} to {MaxCameraDistance.ToString(Inv)}"; return false; }
                        values.Add(f); k++;
                    }
                    break;
                }
                case "c":
                case "orbit":
                case "cobweb":
                case "phase":
                    badTok = actionTok; msg = $"'{a}' is a Math Plane (2D) action; Math Plane 3D scripts take {actions}"; return false;
                default:
                    badTok = actionTok; msg = $"unknown action '{toks[actionTok].Text}' (expected {actions})"; return false;
            }
            if (k < toks.Count) { badTok = k; msg = $"unexpected text after the '{a}' action"; return false; }
            step = new MathPlaneStep(with, duration, ease, action, names, values, text);
            return true;
        }

        private static string PropertyLabel(string prop) => prop switch
        {
            "t" => "t", "matrix" => "the matrix", "caption" => "the caption", "camera" => "the camera",
            _ when prop.StartsWith("alpha:", StringComparison.Ordinal) => "the visibility of " + prop[6..],
            _ when prop.StartsWith("reveal:", StringComparison.Ordinal) => "the drawing of " + prop[7..],
            _ => "the position of " + prop[4..],
        };

        /// <summary>Why the steps don't fit the scene's objects, or null. Reports the member index.</summary>
        public static (int Index, string Message)? Validate(IReadOnlyList<MathPlaneStep> steps, IReadOnlyList<MathPlaneObject> objects)
        {
            var byName = objects.ToDictionary(o => o.Name, StringComparer.Ordinal);
            for (int i = 0; i < steps.Count; i++)
            {
                var s = steps[i];
                if (i == 0 && s.With) return (i, "'with' runs alongside a step, so a step must come first");
                foreach (var n in s.Names)
                {
                    if (!byName.TryGetValue(n, out var o)) return (i, $"no object called '{n}'");
                    if (s.Action == MathPlaneStepAction.Move && !CanMove(o))
                        return (i, $"'move' takes a point, vector, segment or polyline; '{n}' is {KindLabel(o)}");
                    if (s.Action == MathPlaneStepAction.Draw && !CanDraw(o))
                        return (i, $"'draw' reveals a curve, segment, polyline, vector, orbit or path along its length; use 'show' for '{n}'");
                }
            }
            if (MathPlaneScript.FindOverlap(steps) is { } ov)
                return (ov.Second.Index, $"{PropertyLabel(ov.Property)} is already animated by an overlapping member (member {ov.First.Index + 1})");
            return null;
        }

        private static string KindLabel(MathPlaneObject o)
            => MathPlane3DScene.IsOrbit(o) ? "an orbit"
             : o.Kind == MathPlaneObjectKind.Trajectory ? "a path"
             : o.Kind == MathPlaneObjectKind.Surface && o.CurveKind == MathPlaneCurveKind.Fractal ? "a fractal"
             : "a " + o.Kind.ToString().ToLowerInvariant();

        /// <summary>Objects <c>move</c> can drive.</summary>
        public static bool CanMove(MathPlaneObject o)
            => o.Kind is MathPlaneObjectKind.Point or MathPlaneObjectKind.Vector or MathPlaneObjectKind.Segment or MathPlaneObjectKind.Polyline;

        /// <summary>Objects <c>draw</c> can reveal along their length (not points or surfaces).</summary>
        public static bool CanDraw(MathPlaneObject o)
            => o.Kind is MathPlaneObjectKind.Curve or MathPlaneObjectKind.Segment or MathPlaneObjectKind.Polyline
                      or MathPlaneObjectKind.Vector or MathPlaneObjectKind.Trajectory;

        // ── Evaluate ─────────────────────────────────────────────────────────

        /// <summary>The scene and params at script time <paramref name="s"/> (clamped to ≥ 0).
        /// Without steps returns the inputs unchanged. Never mutates <paramref name="p"/>.</summary>
        public static MathPlane3DScriptState Evaluate(MathPlane3DScene scene, FractalParameters p, double s)
        {
            if (!double.IsFinite(s) || s < 0) s = 0;
            var timed = MathPlaneScript.Layout(scene.Steps, out double duration);
            if (timed.Count == 0) return new MathPlane3DScriptState(scene, p, s, 0);

            // With the map off, a matrix member turns it on from the identity at t = 1.
            bool hasMatrix = timed.Any(m => m.Step.Action == MathPlaneStepAction.Matrix);
            bool turnsMapOn = !p.MathPlane3DMapOn && hasMatrix;
            double t = turnsMapOn ? 1 : p.MathPlane3DT, tAt = t;
            var m = turnsMapOn ? new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 } : Matrix(p);
            var mAt = (double[])m.Clone();
            bool touchesMap = turnsMapOn;

            var objects = scene.Objects;
            var byName = objects.ToDictionary(o => o.Name, StringComparer.Ordinal);
            var alpha = new Dictionary<string, double>(StringComparer.Ordinal);
            var alphaAt = new Dictionary<string, double>(StringComparer.Ordinal);
            var pos = new Dictionary<string, (double X, double Y, double Z)>(StringComparer.Ordinal);
            var posAt = new Dictionary<string, (double X, double Y, double Z)>(StringComparer.Ordinal);
            var drawAt = new Dictionary<string, double>(StringComparer.Ordinal);
            string? caption = null, captionAt = null, prevCaptionAt = null;
            double captionAlphaAt = 0, prevCaptionAlphaAt = 0;
            bool reveals = false;
            var camera = MathPlane3DScriptCamera.Identity;
            MathPlane3DScriptCamera? cameraAt = null;

            static double Lerp(double a, double b, double u) => a + (b - a) * u;

            foreach (var mem in timed.OrderBy(x => x.Start))
            {
                var st = mem.Step;
                double u = MathPlaneScript.Progress(mem, s);
                bool begun = s >= mem.Start;
                switch (st.Action)
                {
                    case MathPlaneStepAction.T:
                        touchesMap = true;
                        if (begun) tAt = Lerp(t, st.Values[0], u);
                        t = st.Values[0];
                        break;
                    case MathPlaneStepAction.Matrix:
                        touchesMap = true;
                        for (int k = 0; k < 9; k++)
                        {
                            if (begun) mAt[k] = Lerp(m[k], st.Values[k], u);
                            m[k] = st.Values[k];
                        }
                        break;
                    case MathPlaneStepAction.Show:
                    case MathPlaneStepAction.Hide:
                    {
                        double target = st.Action == MathPlaneStepAction.Show ? 1 : 0;
                        foreach (var n in st.Names)
                        {
                            double from = alpha.TryGetValue(n, out double a0) ? a0 : (byName[n].Visible ? 1 : 0);
                            if (begun) alphaAt[n] = Lerp(from, target, u);
                            alpha[n] = target;
                        }
                        break;
                    }
                    case MathPlaneStepAction.Move:
                    {
                        string n = st.Names[0];
                        var from = pos.TryGetValue(n, out var p0) ? p0 : Anchor(byName[n]);
                        var to = (st.Values[0], st.Values[1], st.Values[2]);
                        if (begun) posAt[n] = (Lerp(from.X, to.Item1, u), Lerp(from.Y, to.Item2, u), Lerp(from.Z, to.Item3, u));
                        pos[n] = to;
                        break;
                    }
                    case MathPlaneStepAction.Draw:
                    {
                        // Strictly after its start, so s = 0 stays the written scene.
                        string n = st.Names[0];
                        reveals = true;
                        if (s > mem.Start) { drawAt[n] = u; alphaAt[n] = 1; }
                        alpha[n] = 1;
                        break;
                    }
                    case MathPlaneStepAction.Caption:
                    {
                        reveals = true;
                        string? text = string.IsNullOrEmpty(st.Text) ? null : st.Text;
                        if (begun)
                        {
                            prevCaptionAt = caption; prevCaptionAlphaAt = caption == null ? 0 : 1 - u;
                            captionAt = text; captionAlphaAt = text == null ? 0 : u;
                        }
                        caption = text;
                        break;
                    }
                    case MathPlaneStepAction.Camera:
                    {
                        var to = new MathPlane3DScriptCamera(st.Values[0], st.Values[1], st.Values.Count > 2 ? st.Values[2] : 1);
                        if (begun)
                            cameraAt = new MathPlane3DScriptCamera(Lerp(camera.Yaw, to.Yaw, u), Lerp(camera.Pitch, to.Pitch, u),
                                                                   u <= 0 ? camera.Distance : u >= 1 ? to.Distance
                                                                   : Math.Exp(Lerp(Math.Log(camera.Distance), Math.Log(to.Distance), u)));
                        camera = to;
                        break;
                    }
                }
            }

            var outObjects = new List<MathPlaneObject>(objects.Count);
            bool changed = false;
            foreach (var o in objects)
            {
                var e = o;
                // Unchanged values leave the object as written (bit-identical at s = 0).
                if (posAt.TryGetValue(o.Name, out var at) && at != Anchor(o)) e = MoveTo(e, at);
                if (alphaAt.TryGetValue(o.Name, out double a))
                {
                    a = Math.Clamp(a, 0, 1);
                    uint baseA = o.Color >> 24;
                    uint na = (uint)Math.Round(baseA * a);
                    var color = (o.Color & 0x00FFFFFFu) | (na << 24);
                    if (na > 0 != o.Visible || color != o.Color) e = e with { Visible = na > 0, Color = color };
                }
                changed |= !ReferenceEquals(e, o);
                outObjects.Add(e);
            }
            var outScene = changed ? scene with { Objects = outObjects } : scene;

            MathPlaneReveal? reveal = reveals
                ? new MathPlaneReveal(drawAt, null, null, 1, captionAt, captionAlphaAt, prevCaptionAt, prevCaptionAlphaAt)
                : null;

            if (cameraAt is { IsIdentity: true }) cameraAt = null;
            var outParams = p;
            if (touchesMap || cameraAt != null)
            {
                outParams = p.Clone();
                if (touchesMap)
                {
                    outParams.MathPlane3DMapOn = p.MathPlane3DMapOn || turnsMapOn;
                    outParams.MathPlane3DT = tAt;
                    (outParams.MathPlane3DM11, outParams.MathPlane3DM12, outParams.MathPlane3DM13) = (mAt[0], mAt[1], mAt[2]);
                    (outParams.MathPlane3DM21, outParams.MathPlane3DM22, outParams.MathPlane3DM23) = (mAt[3], mAt[4], mAt[5]);
                    (outParams.MathPlane3DM31, outParams.MathPlane3DM32, outParams.MathPlane3DM33) = (mAt[6], mAt[7], mAt[8]);
                }
                if (cameraAt is { } c) ApplyCamera(outParams, c);
            }
            return new MathPlane3DScriptState(outScene, outParams, s, duration, reveal, cameraAt);
        }

        private static double[] Matrix(FractalParameters p) => new[]
        {
            p.MathPlane3DM11, p.MathPlane3DM12, p.MathPlane3DM13,
            p.MathPlane3DM21, p.MathPlane3DM22, p.MathPlane3DM23,
            p.MathPlane3DM31, p.MathPlane3DM32, p.MathPlane3DM33,
        };

        /// <summary>The script camera on top of the user's orbit camera in <paramref name="p"/>:
        /// θ += yaw, φ −= pitch (clamped off the poles), distance × factor.</summary>
        public static void ApplyCamera(FractalParameters p, MathPlane3DScriptCamera c)
        {
            const double eps = MathPlane3DCamera.PoleEpsilon;
            p.MathPlane3DCameraTheta += c.Yaw * Math.PI / 180;
            p.MathPlane3DCameraPhi = Math.Clamp(p.MathPlane3DCameraPhi - c.Pitch * Math.PI / 180, eps, Math.PI - eps);
            p.MathPlane3DCameraDistance *= c.Distance;
        }

        /// <summary>The point <c>move</c> drives: a point itself, a vector's tip, a segment's or
        /// polyline's first vertex.</summary>
        public static (double X, double Y, double Z) Anchor(MathPlaneObject o)
            => o.Kind == MathPlaneObjectKind.Vector ? MathPlane3DScene.Tip(o) : MathPlane3DScene.Point(o, 0);

        /// <summary><paramref name="o"/> moved so its <see cref="Anchor"/> is at <paramref name="at"/>.
        /// A vector keeps its tail; a segment or polyline moves rigidly.</summary>
        public static MathPlaneObject MoveTo(MathPlaneObject o, (double X, double Y, double Z) at)
        {
            var c = o.Coords.ToArray();
            if (o.Kind == MathPlaneObjectKind.Vector)
            {
                var (tx, ty, tz) = MathPlane3DScene.Tail(o);
                c[0] = at.X - tx; c[1] = at.Y - ty; c[2] = at.Z - tz;
            }
            else
            {
                double dx = at.X - c[0], dy = at.Y - c[1], dz = at.Z - c[2];
                for (int i = 0; i + 2 < c.Length; i += 3) { c[i] += dx; c[i + 1] += dy; c[i + 2] += dz; }
            }
            return o with { Coords = c };
        }

        /// <summary>The first <paramref name="fraction"/> of a polyline (or of several pieces in
        /// order) by length: whole pieces, then the piece being drawn cut where the length runs
        /// out. 1 or more returns the input.</summary>
        public static List<List<(double X, double Y, double Z)>> Prefix(
            IReadOnlyList<IReadOnlyList<(double X, double Y, double Z)>> pieces, double fraction)
        {
            var result = new List<List<(double X, double Y, double Z)>>();
            if (fraction >= 1)
            {
                foreach (var pc in pieces) result.Add(pc.ToList());
                return result;
            }
            if (!(fraction > 0)) return result;
            double total = 0;
            foreach (var pc in pieces)
                for (int i = 1; i < pc.Count; i++) total += Dist(pc[i - 1], pc[i]);
            double left = total * fraction;
            foreach (var pc in pieces)
            {
                if (pc.Count == 0) continue;
                var cur = new List<(double X, double Y, double Z)> { pc[0] };
                for (int i = 1; i < pc.Count; i++)
                {
                    double d = Dist(pc[i - 1], pc[i]);
                    if (d >= left)
                    {
                        double f = d > 0 ? left / d : 0;
                        var (a, b) = (pc[i - 1], pc[i]);
                        cur.Add((a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f, a.Z + (b.Z - a.Z) * f));
                        result.Add(cur);
                        return result;
                    }
                    left -= d;
                    cur.Add(pc[i]);
                }
                result.Add(cur);
            }
            return result;
        }

        private static double Dist((double X, double Y, double Z) a, (double X, double Y, double Z) b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }
}
