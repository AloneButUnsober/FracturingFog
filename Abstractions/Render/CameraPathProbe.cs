// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/CameraPathProbe.cs
//
// #2077 — the quick "does this camera path go into the object?" check for dive
// and fly-through shots, which (unlike an origin orbit) may legitimately pass
// close to or through the surface. It samples the track at a fixed rate, places
// the camera where the renderer will (CameraGeometry + the zoom rule in
// CameraParamBinding.RendererDistance), and asks the type's distance estimator
// how far that point is from the surface. Runs of samples at or below the
// clearance come back as time ranges the editor can flag in yellow.
//
// The estimator comes from the live view (IDistanceProbeSource — the active 3D
// raymarcher's last frame), so the check reflects the fractal as currently set
// up. Types with no estimator (Mirror Spheres, Math Plane 3D, Cosmic Web) report
// "not checked" rather than "clear".

using System;
using System.Collections.Generic;

using FracturingFog.Models;

namespace FracturingFog.Render
{
    /// <summary>#2077 — a calculator that exposes the distance estimator of its
    /// last frame, for <see cref="CameraPathProbe"/>.</summary>
    public interface IDistanceProbeSource
    {
        /// <summary>The estimator (x, y, z) → distance to the surface (≤ 0 inside)
        /// of the last frame; null before the first or for a type without one.</summary>
        Func<double, double, double, double>? LastDistanceEstimator { get; }
    }

    /// <summary>#2077 — what <see cref="CameraPathProbe.Check"/> found.</summary>
    /// <param name="Checked">False when there was no estimator to ask (the path
    /// is unknown, not clear).</param>
    /// <param name="Inside">Time ranges (seconds) where the camera is at or inside
    /// the clearance.</param>
    /// <param name="MinClearance">The smallest distance estimate along the path
    /// (+∞ when not checked).</param>
    public sealed record CameraPathProbeResult(bool Checked, IReadOnlyList<(double Start, double End)> Inside, double MinClearance)
    {
        /// <summary>Checked and never inside the clearance.</summary>
        public bool Clear => Checked && Inside.Count == 0;

        /// <summary>A short summary for the editor ("" when clear or unchecked).</summary>
        public string Describe()
        {
            if (!Checked || Inside.Count == 0) return "";
            var parts = new List<string>(Inside.Count);
            foreach (var (s, e) in Inside)
                parts.Add(e - s < 1e-6 ? $"{s:0.##} s" : $"{s:0.##}–{e:0.##} s");
            return "The camera enters the object at " + string.Join(", ", parts) + ".";
        }

        internal static readonly CameraPathProbeResult NotChecked =
            new(false, Array.Empty<(double, double)>(), double.PositiveInfinity);
    }

    /// <summary>#2077 — sample a camera track against a distance estimator.</summary>
    public static class CameraPathProbe
    {
        /// <summary>Default samples per second of track time.</summary>
        public const int DefaultSamplesPerSecond = 60;

        /// <summary>
        /// Check <paramref name="track"/> as <paramref name="type"/> plays it at view
        /// <paramref name="viewZoom"/>: every sample whose distance estimate is at or
        /// below <paramref name="clearance"/> is "inside". Samples run at
        /// <paramref name="samplesPerSecond"/> (at least 64 per track, at most 8192),
        /// always including both ends.
        /// </summary>
        public static CameraPathProbeResult Check(CameraTrack track, FractalType type,
            Func<double, double, double, double>? estimator, FractalParameters? parameters = null,
            double viewZoom = 1.0, double clearance = 1e-4, int samplesPerSecond = DefaultSamplesPerSecond)
        {
            ArgumentNullException.ThrowIfNull(track);
            if (estimator is null || track.Keys.Count == 0 || !CameraParamBinding.Supports(type))
                return CameraPathProbeResult.NotChecked;

            var up = CameraParamBinding.UpAxisOf(type);
            double fov = CameraParamBinding.NativeFovDegrees(type, parameters);
            double t0 = track.Keys[0].Time, t1 = track.Keys[^1].Time;
            double span = Math.Max(0.0, t1 - t0);
            int n = (int)Math.Clamp(Math.Ceiling(span * Math.Max(1, samplesPerSecond)), 64, 8192);

            var inside = new List<(double, double)>();
            double minClear = double.PositiveInfinity;
            double runStart = double.NaN, last = t0;
            for (int i = 0; i <= n; i++)
            {
                double t = span > 0 ? t0 + span * i / n : t0;
                var s = track.Evaluate(t, up, fov);
                s = s with { Distance = CameraParamBinding.RendererDistance(type, track, s.Distance, viewZoom) };
                var (x, y, z) = CameraGeometry.PositionOf(s, up);
                double d = estimator(x, y, z);
                if (double.IsNaN(d)) d = double.NegativeInfinity;   // a failed estimate counts as inside
                if (d < minClear) minClear = d;
                bool hit = d <= clearance;
                if (hit && double.IsNaN(runStart)) runStart = t;
                if (!hit && !double.IsNaN(runStart)) { inside.Add((runStart, last)); runStart = double.NaN; }
                last = t;
                if (span <= 0) break;
            }
            if (!double.IsNaN(runStart)) inside.Add((runStart, last));
            return new CameraPathProbeResult(true, inside, minClear);
        }
    }
}
