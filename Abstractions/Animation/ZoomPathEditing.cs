// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Animation/ZoomPathEditing.cs
//
// #2193 — the maths behind the camera path editor's Zoom path mode (the 2D camera
// track of #2188): shape presets (Straight zoom, Zoom + rotate, Zoom to minibrot),
// timing (constant zoom rate / ease in-out / per key), the closed loop, the Julia
// morph path import, and the plane mapping the drawn views use (key centres as
// offsets from a reference view, a click on a frame as an exact world point). UI-free
// so the rules are unit-tested; ViewModels/ZoomPathEditorViewModel drives it.
//
// Constant zoom rate: each segment gets time in proportion to its cost, the decades
// it zooms plus the turns it rotates plus log10(1 + pan), the pan measured in screen
// widths of the shallower key. A pure zoom therefore plays at one zoom ratio per
// second throughout (the Dive rule of #2077). Zoom to minibrot finds the minibrot
// with NucleusFinder.FindMinibrot and frames it with NucleusFinder.Frame (#1186).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;

using FracturingFog.Abstractions.Explore;
using FracturingFog.FFMath;
using FracturingFog.Render;
using FracturingFog.ViewState;

using SysMath = System.Math;

namespace FracturingFog.Abstractions.Animation
{
    /// <summary>#2193 — Zoom path shape presets.</summary>
    public enum ZoomPathShape
    {
        /// <summary>Start to destination at a constant zoom rate.</summary>
        StraightZoom,
        /// <summary>As Straight zoom, turning the picture a whole turn on the way.</summary>
        ZoomAndRotate,
        /// <summary>Straight zoom to the minibrot nearest the destination (Mandelbrot).</summary>
        ZoomToMinibrot,
    }

    public static class ZoomPathEditing
    {
        /// <summary>The smallest segment cost (a key repeated still gets some time).</summary>
        public const double MinSegmentCost = 0.05;

        /// <summary>The plane width at zoom 1 (ViewCamera.PlaneExtent): one screen width.</summary>
        public const double PlaneExtent = ViewCamera.PlaneExtent;

        public static IReadOnlyList<ZoomPathShape> Shapes { get; } =
            new[] { ZoomPathShape.StraightZoom, ZoomPathShape.ZoomAndRotate, ZoomPathShape.ZoomToMinibrot };

        public static string ShapeLabel(ZoomPathShape shape) => shape switch
        {
            ZoomPathShape.ZoomAndRotate => "Zoom + rotate",
            ZoomPathShape.ZoomToMinibrot => "Zoom to minibrot",
            _ => "Straight zoom",
        };

        /// <summary>The Mandelbrot home view (centre −0.5, zoom 1) as a key.</summary>
        public static View2DKey HomeKey() => new() { CenterX = "-0.5", CenterY = "0", ZoomLog10 = 0 };

        /// <summary>Two keys, <paramref name="from"/> at 0 and <paramref name="to"/> at
        /// <paramref name="duration"/>, holding <paramref name="from"/>'s rotation.</summary>
        public static View2DTrack Straight(View2DKey from, View2DKey to, double duration)
            => Two(from, to, duration, from.RotationDeg);

        /// <summary>As <see cref="Straight"/>, turning <paramref name="turns"/> whole
        /// turns clockwise on the way.</summary>
        public static View2DTrack ZoomAndRotate(View2DKey from, View2DKey to, double duration, double turns = 1.0)
            => Two(from, to, duration, from.RotationDeg + 360.0 * turns);

        private static View2DTrack Two(View2DKey from, View2DKey to, double duration, double endRotation)
        {
            ArgumentNullException.ThrowIfNull(from);
            ArgumentNullException.ThrowIfNull(to);
            var a = from.Clone();
            var b = to.Clone();
            a.Time = 0; a.Ease = CameraEase.None;
            b.Time = duration > 0 ? duration : 1.0; b.Ease = CameraEase.None;
            b.RotationDeg = endRotation;
            var t = new View2DTrack { Interpolation = CameraInterpolation.Linear };
            t.Keys.Add(a);
            t.Keys.Add(b);
            return t;
        }

        /// <summary>The key that frames the minibrot nearest <paramref name="near"/>'s
        /// centre, searched within its view (Mandelbrot; NucleusFinder.FindMinibrot,
        /// framed as the home view frames the set). False with a reason when none is
        /// found or the view is past the finder's precision.</summary>
        public static bool TryMinibrotKey(View2DKey near, out View2DKey key, out int period, out string reason,
                                          CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(near);
            key = near.Clone();
            period = 0;
            if (!View2DTrack.TryCentre(near, out var c)) { reason = "The destination's centre can't be read."; return false; }
            double radius = 0.5 * PlaneExtent * SysMath.Pow(10, -near.ZoomLog10);
            if (!(radius > 0) || double.IsInfinity(radius)) { reason = "The destination is too deep for the minibrot search."; return false; }
            var found = NucleusFinder.FindMinibrot(c.ToDeep(), radius, ct: ct);
            if (!found.Found)
            {
                reason = found.Status == NucleusStatus.PrecisionLimit
                    ? "The destination is past the minibrot search's precision (octuple-double)."
                    : "No minibrot found in the destination's view: aim it nearer one.";
                return false;
            }
            var (centre, zoom) = NucleusFinder.Frame(found);
            double l = SysMath.Log10(zoom);
            var exact = ExactCentre.FromDeep(centre, BigFloat.PrecisionForZoom(l));
            var (x, y) = exact.ToStrings();
            key = new View2DKey { Time = near.Time, CenterX = x, CenterY = y, ZoomLog10 = l, RotationDeg = near.RotationDeg, Ease = near.Ease };
            period = found.Period;
            reason = "";
            return true;
        }

        /// <summary>A segment's cost for the constant zoom rate: decades zoomed + turns
        /// rotated + log10(1 + pan in the shallower key's screen widths).</summary>
        public static double SegmentCost(View2DKey a, View2DKey b)
        {
            double cost = SysMath.Abs(b.ZoomLog10 - a.ZoomLog10) + SysMath.Abs(b.RotationDeg - a.RotationDeg) / 360.0;
            if (View2DTrack.TryCentre(a, out var ca) && View2DTrack.TryCentre(b, out var cb, ca.Precision))
            {
                var (dx, dy) = Offset(cb, ca, SysMath.Min(a.ZoomLog10, b.ZoomLog10));
                double pan = SysMath.Sqrt(dx * dx + dy * dy);
                if (double.IsFinite(pan)) cost += SysMath.Log10(1 + pan);
            }
            return SysMath.Max(cost, MinSegmentCost);
        }

        /// <summary>Retime the keys over <paramref name="duration"/>: by segment cost
        /// (constant zoom rate), the same with ease out of the first key and into the last,
        /// or the keys' own times scaled to fit (per key).</summary>
        public static void Retime(View2DTrack track, CameraPathTiming timing, double duration)
        {
            ArgumentNullException.ThrowIfNull(track);
            int n = track.Keys.Count;
            if (n == 0 || !(duration > 0)) return;
            if (n == 1) { track.Keys[0].Time = 0; return; }

            if (timing == CameraPathTiming.PerKey)
            {
                double t0 = track.Keys[0].Time, span = track.Keys[^1].Time - t0;
                for (int i = 0; i < n; i++)
                    track.Keys[i].Time = span > 0 ? (track.Keys[i].Time - t0) / span * duration : duration * i / (n - 1);
                return;
            }

            var cost = new double[n - 1];
            double total = 0;
            for (int i = 0; i < n - 1; i++) total += cost[i] = SegmentCost(track.Keys[i], track.Keys[i + 1]);
            double acc = 0;
            for (int i = 0; i < n; i++)
            {
                track.Keys[i].Time = duration * acc / total;
                if (i < n - 1) acc += cost[i];
                track.Keys[i].Ease = CameraEase.None;
            }
            track.Keys[^1].Time = duration;
            if (timing == CameraPathTiming.EaseInOut)
            {
                if (n == 2) track.Keys[0].Ease = CameraEase.EaseInOut;
                else
                {
                    track.Keys[0].Ease = CameraEase.EaseIn;
                    track.Keys[n - 2].Ease = CameraEase.EaseOut;
                }
            }
        }

        /// <summary>Close the loop: the first key again after the last, <paramref name="gap"/>
        /// seconds on (default: the mean segment time).</summary>
        public static void Close(View2DTrack track, double? gap = null)
        {
            ArgumentNullException.ThrowIfNull(track);
            if (track.Keys.Count < 2 || IsClosed(track)) return;
            double g = gap ?? (track.Keys[^1].Time - track.Keys[0].Time) / (track.Keys.Count - 1);
            var k = track.Keys[0].Clone();
            k.Time = track.Keys[^1].Time + (g > 0 ? g : 1.0);
            track.Keys.Add(k);
        }

        /// <summary>The last key repeats the first (centre text, zoom and rotation).</summary>
        public static bool IsClosed(View2DTrack track)
        {
            if (track.Keys.Count < 3) return false;
            var a = track.Keys[0];
            var b = track.Keys[^1];
            return a.CenterX == b.CenterX && a.CenterY == b.CenterY
                   && a.ZoomLog10 == b.ZoomLog10 && a.RotationDeg == b.RotationDeg;
        }

        /// <summary>A Julia morph path (#1189: the view before the first step, then each
        /// layer) as a zoom path over <paramref name="duration"/>, timed at a constant
        /// zoom rate.</summary>
        public static View2DTrack FromMorphPath(IReadOnlyList<View2DKey> steps, double duration)
        {
            ArgumentNullException.ThrowIfNull(steps);
            var t = new View2DTrack { Interpolation = CameraInterpolation.Linear };
            foreach (var s in steps) t.Keys.Add(s.Clone());
            Retime(t, CameraPathTiming.ConstantSpeed, duration);
            return t;
        }

        /// <summary>(<paramref name="c"/> − <paramref name="origin"/>) in screen widths of
        /// a view at log zoom <paramref name="zoomLog10"/>: exact difference, scaled.</summary>
        public static (double X, double Y) Offset(ExactCentre c, ExactCentre origin, double zoomLog10)
        {
            int prec = SysMath.Max(c.Precision, origin.Precision);
            var (re, im) = View2DTrack.Scaled(BigFloat.Sub(c.Re, origin.Re, prec), BigFloat.Sub(c.Im, origin.Im, prec), zoomLog10);
            return (re / PlaneExtent, im / PlaneExtent);
        }

        /// <summary>The world point under (<paramref name="fx"/>, <paramref name="fy"/>)
        /// (0..1 across and down) of a frame with aspect <paramref name="aspect"/> (w/h)
        /// showing <paramref name="pose"/>: the frame spans PlaneExtent / zoom across its
        /// longer side, turned by the pose's rotation as the export renders it
        /// (world = c + 10^−L·e^(−iθ)·u).</summary>
        public static ExactCentre PointAt(View2DPose pose, double fx, double fy, double aspect)
        {
            double sx = aspect >= 1 ? 1.0 : aspect, sy = aspect >= 1 ? 1.0 / aspect : 1.0;
            double ux = (fx - 0.5) * sx * PlaneExtent, uy = (fy - 0.5) * sy * PlaneExtent;
            double th = -pose.RotationDeg * SysMath.PI / 180.0;
            double cs = SysMath.Cos(th), sn = SysMath.Sin(th);
            double rx = cs * ux - sn * uy, ry = sn * ux + cs * uy;
            int prec = SysMath.Max(pose.Centre.Precision, BigFloat.PrecisionForZoom(pose.ZoomLog10 + 4));
            return pose.Centre.TranslatePixels(rx, ry, SysMath.Pow(10, -pose.ZoomLog10), -pose.ZoomLog10, prec);
        }

        /// <summary>Move <paramref name="key"/>'s centre by (<paramref name="dx"/>,
        /// <paramref name="dy"/>) screen widths of a view at <paramref name="zoomLog10"/>,
        /// added exactly (the key's other digits are kept).</summary>
        public static void Nudge(View2DKey key, double dx, double dy, double zoomLog10)
        {
            if (!View2DTrack.TryCentre(key, out var c)) return;
            int prec = SysMath.Max(c.Precision, BigFloat.PrecisionForZoom(zoomLog10 + 4));
            var moved = c.TranslatePixels(dx * PlaneExtent, dy * PlaneExtent, SysMath.Pow(10, -zoomLog10), -zoomLog10, prec);
            (key.CenterX, key.CenterY) = moved.ToStrings();
        }

        /// <summary><paramref name="pose"/> as a key at <paramref name="time"/>.</summary>
        public static View2DKey KeyOf(View2DPose pose, double time)
        {
            var (x, y) = pose.Centre.ToStrings();
            return new View2DKey { Time = time, CenterX = x, CenterY = y, ZoomLog10 = pose.ZoomLog10, RotationDeg = pose.RotationDeg };
        }

        /// <summary>Insert the played pose at <paramref name="time"/> as a key (sorted in).</summary>
        public static View2DKey InsertAt(View2DTrack track, double time)
        {
            ArgumentNullException.ThrowIfNull(track);
            var k = KeyOf(track.Evaluate(time), time);
            int i = 0;
            while (i < track.Keys.Count && track.Keys[i].Time <= time) i++;
            if (i > 0) k.Ease = track.Keys[i - 1].Ease;
            track.Keys.Insert(i, k);
            return k;
        }

        /// <summary>"1e12" style label for a log zoom.</summary>
        public static string ZoomLabel(double zoomLog10)
            => ZoomLog.FormatLog10(zoomLog10, 3);

        internal static string Invariant(double v) => v.ToString("R", CultureInfo.InvariantCulture);
    }
}
