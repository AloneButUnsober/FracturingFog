// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2381 (spike): line art on the Mandelbrot set's own grid. log z at escape is a conformal map of the exterior: its imaginary part is the external angle
// (times 2^n), its real part the potential (times 2^n). Each step of the iteration doubles both, so the lines at k / 2^m are nested from octave to octave.
// Every pixel takes the octave whose lines are Spacing to 2 Spacing pixels apart, and the lines of the next octave grow in from zero width.
// Nested strokes: Praun, Hoppe, Webb & Finkelstein 2001. Field lines with their doubling compensated: Philip 1992. See Docs/Resources-Bibliography.md#engraving.

using System;

using FracturingFog.Interefaces;

namespace FracturingFog.Engraving;

internal enum ToneRule { Flat, Ramp, Relief }

/// <summary>What happens where a turn of the last z is shorter than one line spacing: solid ink, or the rings alone.</summary>
internal enum NearSet { Solid, Rings }

internal sealed record Style
{
    /// <summary>Pixels between lines at the start of an octave; it grows to twice that before the next lines are full.</summary>
    public double Spacing { get; init; } = 5;
    public ToneRule Rule { get; init; } = ToneRule.Relief;
    public double Tone { get; init; } = 0.35;
    /// <summary>Tone the field lines carry alone; what goes beyond it is shared with the rings (cross-hatch).</summary>
    public double HatchFrom { get; init; } = 0.3;
    public NearSet Near { get; init; } = NearSet.Rings;
    /// <summary>For the checks: switch octaves at once instead of growing the lines.</summary>
    public bool Hard { get; init; }
    /// <summary>For the checks: antialiasing that forgets that a thin line covers less than a pixel.</summary>
    public bool Naive { get; init; }
}

internal readonly record struct Ink(double Coverage, double Tone, int Octave);

internal static class Engraver
{
    /// <summary>Share of a pixel-wide window at distance d from the middle of a line that the line covers. Exact for a straight line and a box one pixel wide.</summary>
    private static double Cover(double d, double width, bool naive) => naive
        ? Math.Clamp(width / 2 + 0.5 - d, 0, 1)
        : Math.Max(0, Math.Min(d + 0.5, width / 2) - Math.Max(d - 0.5, -width / 2));

    /// <summary>Lines at whole x, and new ones half way that have grown to (2^f - 1) of the full width; `period` = pixels per unit of x.</summary>
    private static double Lines(double x, double period, double f, double tone, in Style s)
    {
        double width = tone * s.Spacing, grown = (Math.Pow(2, f) - 1) * width;
        if (s.Hard) (width, grown) = (tone * period, 0);
        double old = Math.Abs(x - Math.Round(x)) * period, half = (0.5 - Math.Abs(x - Math.Round(x))) * period;
        // The line on the other side counts too: in dark tones the gap is narrower than a pixel.
        return Math.Min(1, Cover(old, width, s.Naive) + Cover(period - old, width, s.Naive) + (grown > 0 ? Cover(half, grown, s.Naive) : 0));
    }

    /// <param name="px">|dz/dc| x size of a pixel, both in the same unit</param>
    /// <param name="back">z one, two, ... steps before the last: with them the field lines go on one octave per step closer to the set</param>
    public static Ink At(double zr, double zi, double px, double nx, double ny, in Style s, ReadOnlySpan<(double R, double I)> back = default)
    {
        double mag = Math.Sqrt(zr * zr + zi * zi), log = Math.Log(mag), turn = px / mag / (2 * Math.PI);   // turns of the angle per pixel
        double octave = Math.Clamp(-Math.Log2(turn * s.Spacing), -60, 60); int m = (int)Math.Floor(octave); double f = octave - m, period = s.Spacing * Math.Pow(2, f);
        double distance = log / (2 * Math.PI * turn);   // to the set, in pixels, up to a factor of 2 or so
        double tone = s.Rule switch
        {
            ToneRule.Flat => s.Tone,
            ToneRule.Ramp => 0.08 + 0.72 * Math.Exp(-distance / 120),
            // Light from the upper left on a surface that rises to the set, and a shadow close to it.
            _ => Math.Clamp(0.30 + 0.27 * (nx * 0.64 - ny * 0.77) + 0.45 * Math.Exp(-distance / 25), 0.04, 0.92),
        };
        // The last octave before the lines run out: they give way to the rings (or to ink), so that no edge is seen.
        double keep = Math.Clamp(octave + back.Length, 0, 1);
        if (s.Near == NearSet.Solid) { tone = 1 - (1 - tone) * keep; keep = 1; }
        if (tone >= 1) return new(1, 1, m);
        double lines = keep * Math.Min(tone, s.HatchFrom + 0.45 * Math.Max(0, tone - s.HatchFrom)), rings = 1 - (1 - tone) / (1 - lines);
        double turns = Math.Atan2(zi, zr) / (2 * Math.PI) * Math.Pow(2, m);
        // Fewer than one line per turn: the angle one step earlier tells the two halves apart, and so on.
        if (m < 0 && back.Length >= -m) turns = Math.Atan2(back[-m - 1].I, back[-m - 1].R) / (2 * Math.PI);
        double a = lines > 0 ? Lines(turns, period, f, lines, s) : 0, b = rings > 0 ? Lines(log / (2 * Math.PI) * Math.Pow(2, m), period, f, rings, s) : 0;
        return new(1 - (1 - a) * (1 - b), tone, m);
    }
}

/// <summary>The same theme (relief tone, rings next to the set) in FF's colour language: every input it needs is there already.</summary>
internal static class EngravingSource
{
    public const string Text = """
        let spacing = 5.0;
        let turn = hypot(dzr, dzi) * pxScale / max(mag, 1e-30) / tau;
        let octave = clamp(-log2(max(turn * spacing, 1e-30)), -60.0, 60.0);
        let m = floor(octave);
        let period = spacing * pow(2.0, octave - m);
        let logz = log(max(mag, 1.0001)) / tau;
        let tone = clamp(0.30 + 0.27 * (nx * 0.64 - ny * 0.77) + 0.45 * exp(-(logz / turn) / 25.0), 0.04, 0.92);
        let lines = saturate(octave) * min(tone, 0.3 + 0.45 * max(0.0, tone - 0.3));
        let rings = 1.0 - (1.0 - tone) / (1.0 - lines);
        let grown = pow(2.0, octave - m) - 1.0;
        let x = atan2(zi, zr) / tau * pow(2.0, m);
        let a = abs(x - floor(x + 0.5)) * period;
        let b = 0.5 * period - a;
        let wa = 0.5 * spacing * lines;
        let wb = wa * grown;
        let field = min(1.0, max(0.0, min(a + 0.5, wa) - max(a - 0.5, -wa)) + max(0.0, min(period - a + 0.5, wa) - max(period - a - 0.5, -wa)) + max(0.0, min(b + 0.5, wb) - max(b - 0.5, -wb)));
        let y = logz * pow(2.0, m);
        let c = abs(y - floor(y + 0.5)) * period;
        let d = 0.5 * period - c;
        let wc = 0.5 * spacing * rings;
        let wd = wc * grown;
        let ring = min(1.0, max(0.0, min(c + 0.5, wc) - max(c - 0.5, -wc)) + max(0.0, min(period - c + 0.5, wc) - max(period - c - 0.5, -wc)) + max(0.0, min(d + 0.5, wd) - max(d - 0.5, -wd)));
        let ink = mix(1.0 - (1.0 - field) * (1.0 - ring), 1.0, isInSet);
        let paperR = 0.92248; let paperG = 0.87931; let paperB = 0.76815;
        let inkR = 0.00655; let inkG = 0.00782; let inkB = 0.01521;
        return rgb(1.055 * pow(mix(paperR, inkR, ink), 0.4166667) - 0.055, 1.055 * pow(mix(paperG, inkG, ink), 0.4166667) - 0.055, 1.055 * pow(mix(paperB, inkB, ink), 0.4166667) - 0.055);
        """;
}

/// <summary>The theme. Write writes the coverage (or the tone asked for) as a number instead of a colour, for the checks.</summary>
internal sealed class EngravingMap(Style style) : IColorMapDistanceUnit
{
    public enum Output { Colour, Coverage, Tone }

    public ColorPaletteType Type => ColorPaletteType.Algorithmic;
    public int MaxIterations { get; set; }
    public double PixelScale { get; set; }
    public bool TakesDistanceUnit => true;
    public Output Write { get; init; }
    public uint InSetColor => Write == Output.Colour ? Colour(1) : uint.MaxValue;

    public int Map(float smooth, float distance, int iterations) => unchecked((int)InSetColor);

    public int Map(float smooth, float distance, int iterations, float nx, float ny, float zr, float zi, float dr, float di)
    {
        var ink = Engraver.At(zr, zi, Math.Sqrt((double)dr * dr + (double)di * di) * PixelScale, nx, ny, style);
        return unchecked((int)(Write switch { Output.Colour => Colour(ink.Coverage), Output.Coverage => (uint)(ink.Coverage * (1 << 24)), _ => (uint)((ink.Octave < 0 ? 2 : ink.Tone) * (1 << 24)) }));
    }

    // Paper and ink are mixed in linear light, so a grey pixel has the light of the share of paper it stands for.
    private static readonly double[] Paper = [Linear(0.965), Linear(0.945), Linear(0.890)], Black = [Linear(0.075), Linear(0.085), Linear(0.130)];
    internal static double Linear(double v) => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
    private static uint Encode(double v) => (uint)(255 * (v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055) + 0.5);
    internal static uint Colour(double c) => 0xFF000000u | Encode(Paper[0] + c * (Black[0] - Paper[0])) << 16 | Encode(Paper[1] + c * (Black[1] - Paper[1])) << 8 | Encode(Paper[2] + c * (Black[2] - Paper[2]));
}
