// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Slideshow/MusicPacing.cs
//
// #2403 — the "Follow the music" rules of the Image / Animation slideshow, apart from the
// engine so they can be tested without a render host or a sound card.

using System;

namespace FracturingFog.Slideshow;

/// <summary>
/// Counts beats and says when the theme and the region move on.
///
/// While beats arrive the music leads: only the beat counts end a theme or a region. When
/// they stop (or never start) the timer takes over, so a silent source still moves on.
/// Beats come in on the capture thread, everything else on the slideshow's; one lock.
/// </summary>
public sealed class MusicPacing
{
    /// <summary>No beat for this long: the music does not lead any more. Two beats at the
    /// slowest tempo the detector reports (60 BPM) fit in with room to spare.</summary>
    public const double SilenceSeconds = 4.0;

    /// <summary>The shortest beat-timed fade, at any tempo.</summary>
    public const int MinFadeMs = 120;

    private readonly object _lock = new();
    private int _sinceTheme, _sinceRegion;
    private bool _themeDue, _regionDue;
    private double _lastBeat = double.NegativeInfinity;

    public int BeatsPerTheme { get; set; } = 8;
    public int BeatsPerRegion { get; set; } = 32;

    /// <summary>How long a fade lasts, in beats.</summary>
    public double FadeBeats { get; set; } = 0.75;

    /// <summary>Start of a run, or another beat source.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _sinceTheme = _sinceRegion = 0;
            _themeDue = _regionDue = false;
            _lastBeat = double.NegativeInfinity;
        }
    }

    /// <summary>One detected beat at <paramref name="now"/> (seconds, any steady clock).
    /// A region change wins over a theme change and starts both counts again.</summary>
    public void OnBeat(double now)
    {
        lock (_lock)
        {
            _lastBeat = now;
            _sinceTheme++;
            _sinceRegion++;
            int perRegion = Math.Max(1, BeatsPerRegion);
            int perTheme = Math.Clamp(BeatsPerTheme, 1, perRegion);
            if (_sinceRegion >= perRegion)
            {
                _sinceRegion = _sinceTheme = 0;
                _regionDue = true;
            }
            else if (_sinceTheme >= perTheme)
            {
                _sinceTheme = 0;
                _themeDue = true;
            }
        }
    }

    /// <summary>Beats are arriving: the timer and the number of themes per region stand back.</summary>
    public bool Leads(double now)
    {
        lock (_lock) return now - _lastBeat < SilenceSeconds;
    }

    /// <summary>True once when the beats ask for the next region.</summary>
    public bool TakeRegion()
    {
        lock (_lock) { bool due = _regionDue; if (due) _regionDue = _themeDue = false; return due; }
    }

    /// <summary>True once when the beats ask for the next theme.</summary>
    public bool TakeTheme()
    {
        lock (_lock) { bool due = _themeDue; _themeDue = false; return due; }
    }

    /// <summary>A region is on screen. Changes that came due while it was being rendered and
    /// faded in are dropped, or it would leave again at once; the count runs on, so the
    /// changes stay on the bar.</summary>
    public void RegionShown()
    {
        lock (_lock) _regionDue = _themeDue = false;
    }

    /// <summary>The region ended for another reason than the beats (timer, a skip): count
    /// from here.</summary>
    public void RegionEndedOtherwise()
    {
        lock (_lock) { _sinceRegion = _sinceTheme = 0; _regionDue = _themeDue = false; }
    }

    /// <summary>
    /// Fade frames and the wait between them. With a tempo and beats arriving the fade lasts
    /// <see cref="FadeBeats"/> beats, at least <see cref="MinFadeMs"/>; short fades use fewer
    /// frames, since the wait cannot go much under 30 ms. Otherwise the timer's lengths.
    /// </summary>
    public (int Steps, int StepMs) Fade(int timerFadeMs, int timerSteps, double bpm, double now)
    {
        int steps = Math.Clamp(timerSteps, 2, 200);
        if (!(bpm > 0) || !Leads(now)) return (steps, Math.Max(8, Math.Max(50, timerFadeMs) / steps));
        double fadeMs = Math.Max(MinFadeMs, 60_000.0 / bpm * FadeBeats);
        steps = Math.Clamp((int)(fadeMs / 30.0), 2, steps);
        return (steps, Math.Max(8, (int)Math.Round(fadeMs / steps)));
    }
}
