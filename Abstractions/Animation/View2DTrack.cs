// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Animation/View2DTrack.cs
//
// #2188 (#2077 slice 3) — a 2D camera track for scene shots of the 2D fractals: keys
// hold an exact centre (decimal text, any precision), the zoom as log10 and a rotation;
// playback blends the zoom at a constant rate (log space, as the 3D Dive) and moves the
// centre so the view's fixed point stays put on screen as the zoom grows.
//
// Between two keys the view is a similarity map: world = c + a·u, with u the screen
// position (in 1/zoom units, x right / y down, which FF maps straight onto Re / Im) and
// a = 10^-L · e^(-iθ) (L = log10 zoom, θ = the picture's clockwise turn). The one screen
// point both keys show at the same world point, U = (c1 - c0) / (a0 - a1), stays put:
// c(t) = c_k + (a_k - a(t))·U from either key k. That is the spiral similarity between
// the two frames, blended in the logarithm of a — the classical fixed point of a
// similarity, here applied as the zoom-video practice of zooming about one screen point;
// the primary source of that practice is not identified (Docs/Resources-Bibliography.md,
// "Citations awaiting verification", #2188). Nothing here is claimed as new.
//
// Precision: the keys' centres are exact (ExactCentre, BigFloat), both read at the
// segment's precision; the offset from the deeper key is a double times 10^-L, added
// exactly (ExactCentre.TranslatePixels), so it is good to a few ulps of a screen unit at
// any depth and a dive across hundreds of decades lands on each key exactly.

using System;
using SysMath = System.Math;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json.Serialization;

using FracturingFog.FFMath;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.ViewState;

namespace FracturingFog.Abstractions.Animation
{
    /// <summary>#2188 — one key of a 2D camera track.</summary>
    public sealed class View2DKey
    {
        /// <summary>Seconds into the shot.</summary>
        public double Time { get; set; }

        /// <summary>The centre's real part as decimal text (any number of digits).</summary>
        public string CenterX { get; set; } = "0";

        /// <summary>The centre's imaginary part as decimal text.</summary>
        public string CenterY { get; set; } = "0";

        /// <summary>log10 of the view zoom (the region / view zoom convention): 0 = zoom 1.</summary>
        public double ZoomLog10 { get; set; }

        /// <summary>The picture's turn in degrees; positive turns it clockwise (the 3D
        /// cameras' roll sign).</summary>
        public double RotationDeg { get; set; }

        /// <summary>Time easing across the segment that starts at this key.</summary>
        public CameraEase Ease { get; set; } = CameraEase.None;

        public View2DKey Clone() => (View2DKey)MemberwiseClone();
    }

    /// <summary>#2188 — a 2D view at one instant: exact centre, log zoom, rotation.</summary>
    public readonly record struct View2DPose(ExactCentre Centre, double ZoomLog10, double RotationDeg)
    {
        /// <summary>Past this log zoom the OD limbs no longer hold the centre: the exact
        /// centre must go to the renderer (the OD render contract stops at 1e100).</summary>
        public const double ExactCentreZoomLog10 = 100.0;

        /// <summary>True when the exact centre must reach the renderer.</summary>
        public bool NeedsExactCentre => ZoomLog10 > ExactCentreZoomLog10;

        /// <summary>The double zoom (saturated past double's range).</summary>
        public double Zoom => ZoomLog.FromLog10(ZoomLog10);

        /// <summary>True when the rotation turns the picture (not a whole number of turns).</summary>
        public bool IsRotated => SysMath.IEEERemainder(RotationDeg, 360.0) != 0.0;

        /// <summary>Write the pose onto a view state: the OD limbs (and the exact centre
        /// past <see cref="ExactCentreZoomLog10"/>), the zoom (its log past double) and
        /// (#2223) the turn, which the live view now shows.</summary>
        public void ApplyTo(FractalViewState view)
        {
            ArgumentNullException.ThrowIfNull(view);
            if (NeedsExactCentre) view.SetCenterExact(Centre);
            else view.SetCenter(Centre.ToDeep());
            if (ZoomLog.BeyondDouble(ZoomLog10)) view.SetZoomLog10(ZoomLog10);
            else view.Zoom = SysMath.Pow(10, ZoomLog10);
            view.ViewRotationDeg = double.IsFinite(RotationDeg) ? RotationDeg : 0.0;
        }
    }

    /// <summary>
    /// #2188 — the 2D camera track of a scene shot (see the file header for the blend).
    /// </summary>
    public sealed class View2DTrack
    {
        /// <summary>The keys, in time order.</summary>
        public List<View2DKey> Keys { get; set; } = new();

        /// <summary>How the zoom and rotation bend across keys: Linear = a constant zoom
        /// rate per segment; CatmullRom = the rate changes smoothly through the keys.
        /// Ease / EaseInOut behave as Linear here (use the per-key ease).</summary>
        public CameraInterpolation Interpolation { get; set; } = CameraInterpolation.Linear;

        /// <summary>The last key's time (0 with no keys).</summary>
        [JsonIgnore]
        public double Duration => Keys.Count > 0 ? Keys[^1].Time : 0.0;

        /// <summary>Copy of the track (keys cloned).</summary>
        public View2DTrack Clone()
        {
            var t = new View2DTrack { Interpolation = Interpolation };
            foreach (var k in Keys) t.Keys.Add(k.Clone());
            return t;
        }

        /// <summary>Sort the keys by time (stable).</summary>
        public void Sort()
        {
            var sorted = new List<View2DKey>(Keys);
            sorted.Sort((a, b) => a.Time.CompareTo(b.Time));
            Keys = sorted;
        }

        /// <summary>The key's exact centre, parsed from its text at the most of: its
        /// digits' precision, what its zoom needs and <paramref name="minPrecision"/>. The
        /// text is read at that precision (not widened afterwards), so "0.1" on a shallow
        /// key is the same number as the "0.1…" a deep key starts with. False for
        /// unreadable text.</summary>
        public static bool TryCentre(View2DKey key, out ExactCentre centre, int minPrecision = 0)
        {
            centre = default;
            if (string.IsNullOrWhiteSpace(key.CenterX) || string.IsNullOrWhiteSpace(key.CenterY)) return false;
            int digits = SysMath.Max(ExactCentre.SignificantDigits(key.CenterX), ExactCentre.SignificantDigits(key.CenterY));
            int p = SysMath.Max(SysMath.Max(ExactCentre.PrecisionForDigits(digits), BigFloat.PrecisionForZoom(key.ZoomLog10)), minPrecision);
            return ExactCentre.TryParse(key.CenterX, key.CenterY, out centre, p);
        }

        // The precision a segment's two keys share (each key's own need, the deeper zoom's).
        private static int SegmentPrecision(View2DKey k0, View2DKey k1, double l)
        {
            int d0 = SysMath.Max(ExactCentre.SignificantDigits(k0.CenterX ?? ""), ExactCentre.SignificantDigits(k0.CenterY ?? ""));
            int d1 = SysMath.Max(ExactCentre.SignificantDigits(k1.CenterX ?? ""), ExactCentre.SignificantDigits(k1.CenterY ?? ""));
            double lMax = SysMath.Max(SysMath.Max(k0.ZoomLog10, k1.ZoomLog10), l);
            return SysMath.Max(ExactCentre.PrecisionForDigits(SysMath.Max(d0, d1)), BigFloat.PrecisionForZoom(lMax));
        }

        /// <summary>A key at <paramref name="time"/> holding the view's centre (exact, at
        /// the precision its zoom needs), zoom and (#2223) turn: the view's own
        /// <see cref="FractalViewState.ViewRotationDeg"/> unless
        /// <paramref name="rotationDeg"/> is given.</summary>
        public static View2DKey KeyFromView(FractalViewState view, double time, double? rotationDeg = null)
        {
            ArgumentNullException.ThrowIfNull(view);
            double l = view.ZoomLog10;
            int prec = SysMath.Max(view.CenterExact?.Precision ?? 0, BigFloat.PrecisionForZoom(l));
            var (x, y) = view.GetCenterExact(prec).ToStrings();
            double rot = rotationDeg ?? view.ViewRotationDeg;
            return new View2DKey { Time = time, CenterX = x, CenterY = y, ZoomLog10 = l, RotationDeg = double.IsFinite(rot) ? rot : 0.0 };
        }

        /// <summary>
        /// The pose at <paramref name="time"/> (held at the ends). Throws
        /// <see cref="FormatException"/> when a key's centre text is unreadable.
        /// </summary>
        public View2DPose Evaluate(double time)
        {
            if (Keys.Count == 0) throw new InvalidOperationException("A 2D camera track needs a key.");
            if (Keys.Count == 1 || time <= Keys[0].Time) return PoseOf(Keys[0]);
            if (time >= Keys[^1].Time) return PoseOf(Keys[^1]);

            int i = 0;
            while (i < Keys.Count - 2 && time >= Keys[i + 1].Time) i++;
            var k0 = Keys[i];
            var k1 = Keys[i + 1];
            double span = k1.Time - k0.Time;
            double u = span > 0 ? (time - k0.Time) / span : 1.0;
            double w = CameraKey.ApplyEase(k0.Ease, u);

            double l = Blend(i, w, k => k.ZoomLog10);
            double rot = Blend(i, w, k => k.RotationDeg);
            return new View2DPose(Centre(k0, k1, w, l, rot), l, rot);
        }

        private View2DPose PoseOf(View2DKey k)
            => new(CentreOf(k), k.ZoomLog10, k.RotationDeg);

        private static ExactCentre CentreOf(View2DKey k, int minPrecision = 0)
            => TryCentre(k, out var c, minPrecision) ? c
               : throw new FormatException($"2D camera key at {k.Time.ToString(CultureInfo.InvariantCulture)} s has an unreadable centre.");

        // Log zoom / rotation at segment i, weight w: linear, or uniform Catmull-Rom with
        // phantom end keys extrapolated in a straight line (as the 3D Dive).
        private double Blend(int i, double w, Func<View2DKey, double> f)
        {
            double p1 = f(Keys[i]), p2 = f(Keys[i + 1]);
            if (Interpolation != CameraInterpolation.CatmullRom) return p1 + (p2 - p1) * w;
            double p0 = i > 0 ? f(Keys[i - 1]) : 2 * p1 - p2;
            double p3 = i + 2 < Keys.Count ? f(Keys[i + 2]) : 2 * p2 - p1;
            double w2 = w * w, w3 = w2 * w;
            return 0.5 * (2 * p1 + (-p0 + p2) * w + (2 * p0 - 5 * p1 + 4 * p2 - p3) * w2 + (-p0 + 3 * p1 - 3 * p2 + p3) * w3);
        }

        private const double Log2Of10 = 3.3219280948873622;

        // The centre between two keys at weight w with the blended log zoom l and
        // rotation rot (see the header): the fixed screen point U stays put.
        private static ExactCentre Centre(View2DKey k0, View2DKey k1, double w, double l, double rot)
        {
            int prec = SegmentPrecision(k0, k1, l);
            var c0 = CentreOf(k0, prec);
            var c1 = CentreOf(k1, prec);
            double l0 = k0.ZoomLog10, l1 = k1.ZoomLog10;

            // Δ = c1 - c0 in units of the shallower key's 10^-L (an O(1) double for keys
            // that see each other).
            double lMin = SysMath.Min(l0, l1);
            var (dRe, dIm) = Scaled(BigFloat.Sub(c1.Re, c0.Re, prec), BigFloat.Sub(c1.Im, c0.Im, prec), lMin);

            // a_k / 10^-lMin = 10^(lMin - L_k) · e^(-iθ_k).
            double r0 = SysMath.Pow(10, lMin - l0), r1 = SysMath.Pow(10, lMin - l1);
            double t0 = -k0.RotationDeg * SysMath.PI / 180.0, t1 = -k1.RotationDeg * SysMath.PI / 180.0;
            double denRe = r0 * SysMath.Cos(t0) - r1 * SysMath.Cos(t1);
            double denIm = r0 * SysMath.Sin(t0) - r1 * SysMath.Sin(t1);
            double den2 = denRe * denRe + denIm * denIm;

            // Same zoom and turn: a plain pan, straight across.
            if (den2 < 1e-18)
                return c0.TranslatePixels(dRe * w, dIm * w, SysMath.Pow(10, -lMin), -lMin, prec);

            // U = Δ / (a0 - a1), in screen units (1/zoom).
            double uRe = (dRe * denRe + dIm * denIm) / den2;
            double uIm = (dIm * denRe - dRe * denIm) / den2;

            // Anchor on the deeper key: offset = 10^-l · (10^(l - L_k)·E_k - E(t))·U,
            // E = e^(-iθ). With the deeper key 10^(l - L_k) ≤ 1, so the offset's rounding is
            // a few ulps of U in screen units at any depth; the shallower key would make it
            // 10^(L_k - l) times that (a 1e75 zoom ratio loses 75 digits).
            bool firstDeeper = l0 > l1;
            var ca = firstDeeper ? c0 : c1;
            double la = firstDeeper ? l0 : l1, ta = firstDeeper ? t0 : t1;
            double rho = SysMath.Pow(10, l - la);
            double tw = -rot * SysMath.PI / 180.0;
            double bRe = rho * SysMath.Cos(ta) - SysMath.Cos(tw);
            double bIm = rho * SysMath.Sin(ta) - SysMath.Sin(tw);
            double oRe = bRe * uRe - bIm * uIm;
            double oIm = bRe * uIm + bIm * uRe;
            return ca.TranslatePixels(oRe, oIm, SysMath.Pow(10, -l), -l, prec);
        }

        // (re, im) · 10^lg as doubles: the BigFloat scaled by the power of two nearest
        // below, the rest folded into a double factor in [1, 2).
        internal static (double Re, double Im) Scaled(BigFloat re, BigFloat im, double lg)
        {
            double l2 = lg * Log2Of10;
            double k = SysMath.Floor(l2);
            double m = SysMath.Pow(2, l2 - k);
            return (re.ScaleB((long)k).ToDouble() * m, im.ScaleB((long)k).ToDouble() * m);
        }
    }

    /// <summary>
    /// #2188 — drives a <see cref="View2DTrack"/> on a live <see cref="FractalViewState"/>
    /// through the animation bus (render-completion gated, as the 3D camera). Writes the
    /// centre, zoom and (#2223) turn: the live host renders the turned frame as the
    /// export does.
    /// </summary>
    public sealed class View2DTrackAnimator : IParameterAnimator
    {
        private readonly View2DTrack _track;
        private readonly FractalViewState _view;
        private double _time;

        public View2DTrackAnimator(View2DTrack track, FractalViewState view)
        {
            _track = track ?? throw new ArgumentNullException(nameof(track));
            _view = view ?? throw new ArgumentNullException(nameof(view));
        }

        /// <summary>Wrap at the track's end (the shot loops its camera), else hold.</summary>
        public bool Loop { get; set; } = true;

        public double Time => _time;

        public string Name => "Camera (2D)";

        public bool IsEnabled { get; set; } = true;

        public AnimatableParamCost Cost => AnimatableParamCost.Moderate;

        public void Tick(double dt)
        {
            if (!IsEnabled || _track.Keys.Count == 0) return;
            _time += dt;
            double dur = _track.Duration;
            if (dur > 0)
            {
                if (Loop) _time -= SysMath.Floor(_time / dur) * dur;
                else if (_time > dur) _time = dur;
            }
            try { _track.Evaluate(_time).ApplyTo(_view); }
            catch (FormatException) { IsEnabled = false; }   // an unreadable key: stop, don't throw per frame
        }

        public void Reset() => _time = 0.0;
    }
}
