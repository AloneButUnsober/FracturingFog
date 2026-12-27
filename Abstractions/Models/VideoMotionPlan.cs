// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/VideoMotionPlan.cs
//
// #947 — frame-indexed motion math for batch (offline) video, shared so the
// headless renderer moves every fractal family the way the interactive video
// slideshow does (#91-#94, #806) without depending on the engine's wall-clock
// loop. Pure functions of the eased progress e ∈ [0, 1]:
//
//   • Zoomable2D  → plane log-zoom (FractalMotionCapabilities.SupportsVideoZoomLeg)
//   • Raymarch3D  → camera dolly: log-lerp Zoom from Authored/6 to Authored
//                   (every 3D calc uses CameraDistance / Zoom), optional orbit
//   • NonSpatial  → param sweep (Logistic r-window pan, AcidWarp flow) or a
//                   Ken-Burns pan/zoom of a single rendered frame
//
// The constants mirror FractalRenderHost.Video (CameraLegEstablishingFactor,
// Ken-Burns 1.08–1.14×, Logistic 3.5/Zoom span, AcidWarp +1.5 lengths).
// NB: System.Math is spelled out — FracturingFog.Abstractions.Math shadows it.

using System;

namespace FracturingFog.Models
{
    /// <summary>
    /// How a video moves — requested by batch video / slideshow (#947/#948:
    /// <c>--video-motion</c>) and the interactive Video Zoom + video slideshow
    /// (#954). Auto picks per fractal family (FractalMotionCapabilities); an
    /// explicit mode is adapted to the family by <see cref="VideoMotionPlan.Resolve"/>.
    /// </summary>
    public enum VideoMotionMode
    {
        Auto,
        /// <summary>Log-zoom from the start view to the target (3D: camera dolly).</summary>
        Zoom,
        /// <summary>Render once and hold the frame.</summary>
        Hold,
        /// <summary>Render once, slow image-space pan + zoom of the frame.</summary>
        KenBurns,
        /// <summary>Re-render with a swept family param (Logistic r-window,
        /// AcidWarp flow, #1524 Billiard Rays' rays arriving). Other families fall
        /// back to Ken-Burns.</summary>
        Sweep,
        /// <summary>#1699 — play a Math Plane scene's script: frame k is drawn at script
        /// time k / fps, with the authored view (no zoom or drift).</summary>
        Script,
        /// <summary>#1438 — fly through the layers of a region's saved Julia morph path
        /// (<see cref="FracturingFog.Abstractions.Explore.MorphFlight"/>). A view without a
        /// path falls back to Auto; a video slideshow in this mode plays only regions with one.</summary>
        JuliaMorph,
    }

    /// <summary>A resolved per-video motion for one fractal family.</summary>
    public enum VideoMotionKind
    {
        /// <summary>Plane log-zoom (2D).</summary>
        Zoom,
        /// <summary>Camera dolly via the Zoom → CameraDistance/Zoom contract (3D).</summary>
        Dolly,
        /// <summary>One render, held.</summary>
        Hold,
        /// <summary>One render, image-space pan + zoom.</summary>
        KenBurns,
        /// <summary>Per-frame re-render with a swept family param.</summary>
        Sweep,
        /// <summary>#1699 — per-frame re-render at script time frame / fps.</summary>
        Script,
        /// <summary>#1438 — flight through a saved Julia morph path's layers (2D).</summary>
        JuliaMorph,
    }

    public static class VideoMotionPlan
    {
        /// <summary>Dolly starts this many times wider than the authored framing.</summary>
        public const double CameraEstablishingFactor = 6.0;
        /// <summary>Authored 3D zoom floor (region plane zoom is meaningless for 3D).</summary>
        public const double CameraAuthoredZoomFloor = 1.0;
        /// <summary>AcidWarp flow advance over a sweep, in pattern lengths.</summary>
        public const double AcidWarpSweepLengths = 1.5;
        /// <summary>Logistic visible r-window width at Zoom 1 (LogisticCalculator, W ≥ H).</summary>
        public const double LogisticSpanAtZoom1 = 3.5;

        /// <summary>#1438 — the modes the Video Zoom and Slideshow forms offer, in the order they
        /// show them (Script is a --batch mode: live, Auto plays a script).</summary>
        public static readonly VideoMotionMode[] FormModes =
        {
            VideoMotionMode.Auto, VideoMotionMode.Zoom, VideoMotionMode.Hold, VideoMotionMode.KenBurns,
            VideoMotionMode.Sweep, VideoMotionMode.JuliaMorph,
        };

        /// <summary>The form position of <paramref name="mode"/> (Auto's when it is not offered).</summary>
        public static int FormIndex(VideoMotionMode mode) => System.Math.Max(0, Array.IndexOf(FormModes, mode));

        /// <summary>Cubic smoothstep, the batch zoom easing.</summary>
        public static double SmoothStep(double t)
        {
            t = System.Math.Clamp(t, 0.0, 1.0);
            return t * t * (3.0 - 2.0 * t);
        }

        /// <summary>Quintic smootherstep, the hold / sweep easing.</summary>
        public static double SmootherStep(double t)
        {
            t = System.Math.Clamp(t, 0.0, 1.0);
            return t * t * t * (t * (t * 6.0 - 15.0) + 10.0);
        }

        /// <summary>
        /// Resolve the motion for <paramref name="type"/>. <see cref="VideoMotionMode.Auto"/>
        /// picks by family; an explicit request that doesn't fit the family is
        /// adapted (Zoom on a non-spatial type → Ken-Burns, Sweep on a non-sweepable
        /// type → Ken-Burns) and <paramref name="note"/> explains why.
        /// </summary>
        /// <param name="hasScript">#1699 — the view is a Math Plane scene with a script:
        /// Auto plays it; an explicit Script without one falls back to Auto. #2217: a Math
        /// Plane 3D scene's script plays the same way.</param>
        /// <param name="hasMorphPath">#1438 — the view's region carries a Julia morph path that can
        /// be flown: an explicit JuliaMorph plays it (Auto keeps the plain zoom).</param>
        public static VideoMotionKind Resolve(FractalType type, VideoMotionMode requested, out string? note, bool hasScript = false,
                                              bool hasMorphPath = false)
        {
            note = null;
            if (requested == VideoMotionMode.JuliaMorph)
            {
                if (hasMorphPath) return VideoMotionKind.JuliaMorph;
                note = "Julia morph motion needs a region saved with its morph path (within the video's depth) — using auto.";
                requested = VideoMotionMode.Auto;
            }
            var cls = FractalMotionCapabilities.MotionClass(type);
            bool sweepable = FractalMotionCapabilities.SupportsVideoParamSweep(type);
            bool scriptFamily = type is FractalType.MathPlane or FractalType.MathPlane3D;
            bool scripted = hasScript && scriptFamily;
            if (requested == VideoMotionMode.Script)
            {
                if (scripted) return VideoMotionKind.Script;
                note = scriptFamily
                    ? (type == FractalType.MathPlane ? "the Math Plane scene" : "the Math Plane 3D scene")
                      + " has no script (step / with lines) — using auto."
                    : $"script motion plays a Math Plane or Math Plane 3D script, not {type} — using auto.";
                requested = VideoMotionMode.Auto;
            }
            else if (requested == VideoMotionMode.Auto && scripted)
                return VideoMotionKind.Script;
            switch (requested)
            {
                case VideoMotionMode.Hold: return VideoMotionKind.Hold;
                case VideoMotionMode.KenBurns: return VideoMotionKind.KenBurns;
                case VideoMotionMode.Sweep:
                    if (sweepable || FractalMotionCapabilities.SupportsVideoRayReveal(type)) return VideoMotionKind.Sweep;
                    note = $"{type} has no smooth param sweep (only Logistic / AcidWarp / BilliardRays) — using Ken-Burns.";
                    return VideoMotionKind.KenBurns;
                case VideoMotionMode.Zoom:
                    if (cls == FractalMotionClass.NonSpatial)
                    {
                        note = $"Zoom is a no-op for non-spatial {type} — using Ken-Burns.";
                        return VideoMotionKind.KenBurns;
                    }
                    return cls == FractalMotionClass.Raymarch3D ? VideoMotionKind.Dolly : VideoMotionKind.Zoom;
                default:
                    return cls switch
                    {
                        FractalMotionClass.Zoomable2D => VideoMotionKind.Zoom,
                        FractalMotionClass.Raymarch3D => VideoMotionKind.Dolly,
                        _ => sweepable ? VideoMotionKind.Sweep : VideoMotionKind.KenBurns,
                    };
            }
        }

        /// <summary>#1699 — frames in a script video of <paramref name="scriptSeconds"/>: one per
        /// 1 / fps from s = 0, the last on the final state (s = D); at least 2.</summary>
        public static int ScriptFrameCount(double scriptSeconds, int fps)
            => System.Math.Max(2, (int)System.Math.Round(System.Math.Max(0, scriptSeconds) * System.Math.Max(fps, 1)) + 1);

        /// <summary>#1699 — the script time of frame <paramref name="frame"/>: frame / fps.</summary>
        public static double ScriptFrameTime(int frame, int fps) => frame / (double)System.Math.Max(fps, 1);

        /// <summary>3D dolly endpoints: (wide establishing zoom, authored zoom).</summary>
        public static (double Wide, double Authored) CameraDolly(double authoredZoom)
        {
            double a = System.Math.Max(authoredZoom, CameraAuthoredZoomFloor);
            return (a / CameraEstablishingFactor, a);
        }

        /// <summary>Log-interpolated zoom between two endpoints at eased progress e.</summary>
        public static double LogLerpZoom(double z0, double z1, double e)
            => System.Math.Exp(System.Math.Log(z0) + (System.Math.Log(z1) - System.Math.Log(z0)) * e);

        /// <summary>Logistic sweep: pan the r-window half its width.</summary>
        public static double LogisticSweepX(double startX, double zoom, double e)
            => startX + 0.5 * (LogisticSpanAtZoom1 / System.Math.Max(1e-6, zoom)) * e;

        /// <summary>AcidWarp sweep: advance the flow position.</summary>
        public static double AcidWarpSweepFlow(double startFlow, double e)
            => startFlow + AcidWarpSweepLengths * e;

        /// <summary>#1524 — Billiard Rays reveal: the sweep progress at time <paramref name="t"/> of the
        /// leg (linear, so the rays arrive at an even rate), up to the view's own progress.</summary>
        public static double RayRevealProgress(double authored, double t)
            => System.Math.Clamp(authored, 0.0, 1.0) * System.Math.Clamp(t, 0.0, 1.0);

        /// <summary>#1524 — batches a live reveal of <paramref name="seconds"/> is split into (12 a second).</summary>
        public static int RayRevealBatches(double seconds)
            => System.Math.Clamp((int)(seconds * 12.0), 16, 240);

        /// <summary>Orbit azimuth (radians) at eased progress e.</summary>
        public static double OrbitTheta(double theta0, double orbitDegrees, double e)
            => theta0 + orbitDegrees * System.Math.PI / 180.0 * e;
    }

    /// <summary>A Ken-Burns path: zoom in to <see cref="ZoomEnd"/> drifting toward a
    /// point, eased; frame 0 is the full frame.</summary>
    public readonly record struct KenBurnsPath(double ZoomEnd, double EndFracX, double EndFracY)
    {
        /// <summary>Random path in the interactive range (1.08–1.14×, any target).</summary>
        public static KenBurnsPath Random(Random rng)
            => new(1.08 + 0.06 * rng.NextDouble(), rng.NextDouble(), rng.NextDouble());

        /// <summary>Source sub-rectangle (x, y, w, h) of a w×h frame at eased progress e.</summary>
        public (double X, double Y, double W, double H) Rect(double e, int w, int h)
        {
            double z = 1.0 + (ZoomEnd - 1.0) * e;
            double vw = w / z, vh = h / z;
            return ((w - vw) * (0.5 + (EndFracX - 0.5) * e),
                    (h - vh) * (0.5 + (EndFracY - 0.5) * e),
                    vw, vh);
        }
    }
}
