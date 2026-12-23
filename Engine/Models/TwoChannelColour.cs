// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Models/TwoChannelColour.cs (#2266, epic #2159 C6)
//
// Colour from two channels at once: a 2D palette and the ways a channel becomes a palette
// coordinate. The maths is Dual Orbit's (#1122, Docs/Technical/DualOrbit-Coloring-RnD.md §3.C),
// moved here so that calculator and the Bivariate theme kind share one copy:
//
//   • TwoChannelPalette   the square blended in OkLab (Ottosson 2020) between four corners, with the
//                         Okabe-Ito blue / amber built-in, and "hue by lightness";
//   • JointEqualiser      each channel's empirical distribution at the value (mid-rank for ties), so
//                         each channel alone is spread evenly over [0, 1] (the copula transform);
//   • TwoChannelFrame     one frame's equalisation: the values are recorded while the frame renders
//                         and the pixels coloured once all of them are known.
//
// Credits: Docs/Resources-Bibliography.md (Ottosson; Okabe & Ito; Trumbo 1981 as prior art for bivariate colour maps).

using System;
using System.Threading.Tasks;

using FracturingFog.Interefaces;

namespace FracturingFog.Models;

/// <summary>#2266 — a theme that colours a pixel from two channels.</summary>
public interface ITwoChannelColorMap : IColorMap
{
    /// <summary>Spread each channel evenly over the frame. The pixels can then only be coloured when the
    /// whole frame is known, so a calculator that supports it finishes the frame with
    /// <see cref="TwoChannelFrame"/>; one that does not gets the plain per-pixel mapping.</summary>
    bool Equalise { get; }

    /// <summary>The second escape-time channel is the orbit-trap distance, not the distance estimate.</summary>
    bool SecondIsTrap { get; }

    /// <summary>The palette at (u, v), both in [0, 1].</summary>
    uint ColourAt(double u, double v);

    /// <summary>The two raw channels of a physics outcome, each in [0, 1] before any equalisation;
    /// false when the outcome has no value (it is drawn in the in-set colour).</summary>
    bool OutcomeChannels(in OutcomeSample s, out double a, out double b);
}

/// <summary>#1122 / #2266 — colours of the unit square.</summary>
public static class TwoChannelPalette
{
    /// <summary>One corner in OkLab.</summary>
    public readonly record struct Corner(float L, float A, float B)
    {
        public static Corner FromRgb(byte r, byte g, byte b)
        {
            GradientColorSpaces.RgbToOkLab(r, g, b, out float l, out float a, out float bb);
            return new Corner(l, a, bb);
        }
    }

    // BlueAmberSquare: near-black, blue #0072B2, amber #E69F00 (Okabe-Ito), near-white.
    public static readonly Corner Dark = new(0.20f, 0f, 0f), Blue = Corner.FromRgb(0x00, 0x72, 0xB2),
                                  Amber = Corner.FromRgb(0xE6, 0x9F, 0x00), Light = new(0.96f, 0f, 0f);

    /// <summary>The square between four corners at (u, v), bilinear in OkLab.</summary>
    public static uint Square(in Corner c00, in Corner c10, in Corner c01, in Corner c11, double u, double v)
    {
        u = Math.Clamp(u, 0, 1); v = Math.Clamp(v, 0, 1);
        float Mix(float a00, float a10, float a01, float a11)
            => (float)((1 - u) * (1 - v) * a00 + u * (1 - v) * a10 + (1 - u) * v * a01 + u * v * a11);
        GradientColorSpaces.OkLabToRgb(
            Mix(c00.L, c10.L, c01.L, c11.L), Mix(c00.A, c10.A, c01.A, c11.A), Mix(c00.B, c10.B, c01.B, c11.B),
            out float r, out float g, out float b);
        return Pack(r, g, b);
    }

    /// <summary>The built-in colour-blind-safe square: near-black (0, 0), blue (1, 0), amber (0, 1),
    /// near-white (1, 1).</summary>
    public static uint BlueAmberSquare(double u, double v) => Square(Dark, Blue, Amber, Light, u, v);

    /// <summary>"Hue by lightness": a gradient colour <paramref name="argb"/> (taken at u) with its
    /// brightness from v, 0.35 at 0 to 1 at 1.</summary>
    public static uint ByLightness(uint argb, double v)
    {
        double k = 0.35 + 0.65 * Math.Clamp(v, 0, 1);
        uint Ch(int sh) => (uint)Math.Clamp(((argb >> sh) & 0xFF) * k + 0.5, 0, 255);
        return (argb & 0xFF000000u) | (Ch(16) << 16) | (Ch(8) << 8) | Ch(0);
    }

    internal static uint Pack(float r, float g, float b)
        => 0xFF000000u | ((uint)(r + 0.5f) << 16) | ((uint)(g + 0.5f) << 8) | (uint)(b + 0.5f);

    /// <summary>An unbounded non-negative value as a coordinate: x / (x + k), 0.5 at x = k.</summary>
    public static double Saturate(double x, double k) => x / (x + k);
}

/// <summary>#1122 / #2266 — the empirical distribution of a channel.</summary>
public static class JointEqualiser
{
    /// <summary>Mid-rank of <paramref name="x"/> in ascending <paramref name="sorted"/>, in [0, 1]
    /// (0.5 when there is at most one value).</summary>
    public static double Rank(float[] sorted, float x)
        => sorted.Length <= 1 ? 0.5 : 0.5 * (LowerBound(sorted, x) + UpperBound(sorted, x)) / sorted.Length;

    private static int LowerBound(float[] a, float x)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi) { int m = (lo + hi) >> 1; if (a[m] < x) lo = m + 1; else hi = m; }
        return lo;
    }

    private static int UpperBound(float[] a, float x)
    {
        int lo = 0, hi = a.Length;
        while (lo < hi) { int m = (lo + hi) >> 1; if (a[m] <= x) lo = m + 1; else hi = m; }
        return lo;
    }
}

/// <summary>#2266 — one frame of an equalising two-channel theme. A physics calculator records each
/// pixel's outcome and calls <see cref="Finish"/> after the last one; the escape-time calculators keep
/// their channels in buffers already and call <see cref="FinishEscape"/>. Pixels that were never
/// recorded (no launch, no fate) keep the colour they have.</summary>
public sealed class TwoChannelFrame
{
    private readonly ITwoChannelColorMap _map;
    private readonly float[] _a, _b;   // NaN = not recorded

    private TwoChannelFrame(ITwoChannelColorMap map, int pixels)
    {
        _map = map;
        _a = new float[pixels]; _b = new float[pixels];
        Array.Fill(_a, float.NaN);
    }

    /// <summary>The theme colours a pixel from the whole frame: no pixel mask, no separate tiles.</summary>
    public static bool NeedsWholeFrame(IColorMap? map) => map is ITwoChannelColorMap { Equalise: true };

    /// <summary>A recorder for this frame; null unless the theme equalises.</summary>
    public static TwoChannelFrame? For(IColorMap map, int pixels)
        => map is ITwoChannelColorMap { Equalise: true } two ? new TwoChannelFrame(two, pixels) : null;

    /// <summary>Keep the channels of pixel <paramref name="idx"/> (safe from several threads for
    /// different pixels).</summary>
    public void Record(int idx, in OutcomeSample s)
    {
        if (!_map.OutcomeChannels(in s, out double a, out double b)) return;
        _a[idx] = Clean((float)a); _b[idx] = Clean((float)b);
    }

    /// <summary>Pixel <paramref name="idx"/> is drawn some other way after all.</summary>
    public void Forget(int idx) => _a[idx] = float.NaN;

    /// <summary>Colour every recorded pixel.</summary>
    public void Finish(uint[] color) => Apply(_map, color, _a, _b, i => !float.IsNaN(_a[i]));

    /// <summary>The escape-time frame: the escaped pixels of <paramref name="color"/> recoloured from the
    /// smooth count and the second channel. No-op unless the theme equalises.</summary>
    public static void FinishEscape(IColorMap map, uint[] color, int[] iterations, int maxIterations, float[] smooth, float[] second)
    {
        if (map is not ITwoChannelColorMap { Equalise: true } two) return;
        int n = color.Length;
        if (iterations.Length < n || smooth.Length < n || second.Length < n) return;
        Apply(two, color, smooth, second, i => iterations[i] < maxIterations);
    }

    // A value that is not a number would break the sort's order: it counts as the smallest.
    private static float Clean(float x) => float.IsNaN(x) ? 0f : x;

    /// <summary>Colour the used pixels by the ranks of the two channels among them.</summary>
    internal static void Apply(ITwoChannelColorMap map, uint[] color, float[] a, float[] b, Func<int, bool> used)
    {
        int n = color.Length, count = 0;
        for (int i = 0; i < n; i++) if (used(i)) count++;
        if (count == 0) return;
        float[] sa = new float[count], sb = new float[count];
        for (int i = 0, j = 0; i < n; i++) if (used(i)) { sa[j] = Clean(a[i]); sb[j++] = Clean(b[i]); }
        Parallel.Invoke(() => Array.Sort(sa), () => Array.Sort(sb));
        const int Chunk = 4096;
        Parallel.For(0, (n + Chunk - 1) / Chunk, k =>
        {
            for (int i = k * Chunk, end = Math.Min(n, i + Chunk); i < end; i++)
                if (used(i)) color[i] = map.ColourAt(JointEqualiser.Rank(sa, Clean(a[i])), JointEqualiser.Rank(sb, Clean(b[i])));
        });
    }
}
