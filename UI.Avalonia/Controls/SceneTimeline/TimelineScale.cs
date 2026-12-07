// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2078 — seconds ↔ pixels for the Scene Editor timeline: zoom (pixels per
// second) and horizontal scroll (the second at the left edge). Pure, so the
// mapping, zoom-about-the-pointer and ruler steps are unit-tested.
//
// Ruler steps follow the 1-2-5 "nice number" ladder (… 0.5, 1, 2, 5, 10 …),
// after Heckbert's "Nice Numbers for Graph Labels" (Graphics Gems, 1990; see
// Docs/Resources-Bibliography.md): the smallest nice step whose labels sit at
// least a minimum distance apart.

using System;

namespace FracturingFog.UI.Avalonia.Controls.SceneTimeline;

/// <summary>Seconds ↔ pixels for the timeline (#2078).</summary>
public sealed class TimelineScale
{
    /// <summary>Gap before second 0 at the far left, pixels.</summary>
    public const double Pad = 8;

    public const double MinPixelsPerSecond = 0.5;
    public const double MaxPixelsPerSecond = 2000;

    private double _pps = 12;

    /// <summary>Zoom: pixels per second.</summary>
    public double PixelsPerSecond
    {
        get => _pps;
        set => _pps = Math.Clamp(double.IsFinite(value) ? value : 12, MinPixelsPerSecond, MaxPixelsPerSecond);
    }

    /// <summary>Scroll: the second at the left edge (after <see cref="Pad"/>).</summary>
    public double ScrollSeconds { get; set; }

    /// <summary>The x of scene second <paramref name="seconds"/>.</summary>
    public double X(double seconds) => Pad + (seconds - ScrollSeconds) * _pps;

    /// <summary>The scene second at <paramref name="x"/>.</summary>
    public double Seconds(double x) => ScrollSeconds + (x - Pad) / _pps;

    /// <summary>Zoom by <paramref name="factor"/> keeping the second under
    /// <paramref name="x"/> where it is.</summary>
    public void ZoomAt(double x, double factor)
    {
        if (!(factor > 0) || !double.IsFinite(factor)) return;
        double t = Seconds(x);
        PixelsPerSecond = _pps * factor;
        ScrollSeconds = t - (x - Pad) / _pps;
    }

    /// <summary>Show the whole scene (<paramref name="totalSeconds"/>) in
    /// <paramref name="width"/> pixels.</summary>
    public void Fit(double totalSeconds, double width)
    {
        double usable = Math.Max(40, width - 2 * Pad);
        PixelsPerSecond = usable / Math.Max(1.0, totalSeconds);
        ScrollSeconds = 0;
    }

    /// <summary>Keep the scroll between the start and a little past the end.</summary>
    public void ClampScroll(double totalSeconds, double width)
    {
        double visible = Math.Max(0, (width - 2 * Pad) / _pps);
        double max = Math.Max(0, totalSeconds - visible * 0.5);
        ScrollSeconds = Math.Clamp(ScrollSeconds, 0, max);
    }

    /// <summary>The ruler step, seconds: the smallest of … 0.1, 0.2, 0.5, 1, 2, 5,
    /// 10 … (plus 15 / 30 / 60 s steps for minutes) at least
    /// <paramref name="minPixels"/> apart at <paramref name="pixelsPerSecond"/>.</summary>
    public static double TickStep(double pixelsPerSecond, double minPixels = 56)
    {
        if (!(pixelsPerSecond > 0)) return 1;
        double minSeconds = minPixels / pixelsPerSecond;
        // Whole minutes read better than 20 s / 50 s steps.
        if (minSeconds > 10 && minSeconds <= 15) return 15;
        if (minSeconds > 15 && minSeconds <= 30) return 30;
        if (minSeconds > 30 && minSeconds <= 60) return 60;
        double p = Math.Pow(10, Math.Floor(Math.Log10(minSeconds)));
        foreach (double m in new[] { 1.0, 2.0, 5.0, 10.0 })
            if (m * p >= minSeconds - 1e-12) return m * p;
        return 10 * p;
    }

    /// <summary>Ruler label for <paramref name="seconds"/> at ruler step
    /// <paramref name="step"/>: "1m30s", "45s", "2.5s".</summary>
    public static string Label(double seconds, double step)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (step >= 1 && seconds >= 60)
        {
            int m = (int)(seconds / 60 + 1e-9);
            double s = seconds - m * 60;
            return s < 0.05 ? $"{m}m" : string.Create(inv, $"{m}m{s:0}s");
        }
        return step >= 1 ? string.Create(inv, $"{seconds:0}s") : string.Create(inv, $"{seconds:0.0}s");
    }
}
