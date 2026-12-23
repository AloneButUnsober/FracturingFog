// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// BasinFieldPass.cs (#2285, epic #2159)
//
// Draws a basin field (BasinField) over a finished frame, from the outcomes the calculator kept: every
// calculator with outcomes calls Apply at the end of its Calculate, so the live view, posters, --batch,
// video and previews all get it. A pixel's colour then depends on its neighbours: no pixel mask (Active
// goes into MaskExact), no cluster tiles (SubRectTiling). Pixels that are not launches keep their colour.
//
// The colours are one fixed scale, dark - blue - amber - white, not the theme: a value must read the same
// in every view. Entropy: the amber point is ln 2, the most two outcomes can give. Uncertainty: 1 - alpha,
// so a smooth boundary is blue and a more fractal one brighter; no boundary in the window is dark. Blue
// and amber are the Okabe-Ito ones (Docs/Resources-Bibliography.md).

using System;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Calculators;

namespace FracturingFog.Models;

public static class BasinFieldPass
{
    /// <summary>The scale's stops: value, RGB.</summary>
    private static readonly (double At, uint Rgb)[] Scale = { (0, 0x10131A), (0.25, 0x0072B2), (0.5, 0xE69F00), (1, 0xFFFFFF) };

    /// <summary>The scale value of a smooth boundary (alpha = 1) in the uncertainty field.</summary>
    public const double SmoothBoundary = 0.25;

    /// <summary>#2264 — the boundary line and the marker for three or more outcomes.</summary>
    public const uint EdgeRgb = 0x10131A, WadaRgb = 0xFFFFFF;

    /// <summary>A field replaces the outcome colours.</summary>
    public static bool FieldOn(FractalParameters p) => p.BasinField is BasinField.Entropy or BasinField.Uncertainty;

    /// <summary>A field or an overlay is on: the frame's colours read neighbouring pixels.</summary>
    public static bool Active(FractalParameters p) => FieldOn(p) || p.BasinEdge > 0 || p.BasinShade > 0 || p.BasinWada;

    /// <summary>The scale's colour at <paramref name="t"/>, 0..1.</summary>
    public static uint ColourAt(double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        int k = 1;
        while (k < Scale.Length - 1 && t > Scale[k].At) k++;
        var (a, b) = (Scale[k - 1], Scale[k]);
        double f = (t - a.At) / (b.At - a.At);
        uint C(int shift) => (uint)Math.Round(((a.Rgb >> shift) & 0xFF) * (1 - f) + ((b.Rgb >> shift) & 0xFF) * f);
        return 0xFF000000u | C(16) << 16 | C(8) << 8 | C(0);
    }

    /// <summary>The scale value of a local entropy in nats: 0.5 at ln 2.</summary>
    public static double EntropyValue(double s) => s / (2 * Math.Log(2.0));

    /// <summary>The scale value of a local exponent: <see cref="SmoothBoundary"/> at 1 or above, 1 at 0, and 0
    /// without a boundary (NaN).</summary>
    public static double ExponentValue(double alpha)
        => double.IsNaN(alpha) ? 0.0 : SmoothBoundary + (1 - SmoothBoundary) * Math.Clamp(1.0 - alpha, 0.0, 1.0);

    /// <summary>Draw the field <paramref name="p"/> asks for over <paramref name="color"/>.</summary>
    public static void Apply(FractalParameters p, sbyte[] outcomes, int width, int height, uint[] color, CancellationToken ct = default)
    {
        if (Active(p) && !ct.IsCancellationRequested) Apply(p, Array.ConvertAll(outcomes, g => (int)g), width, height, color, ct);
    }

    /// <inheritdoc cref="Apply(FractalParameters, sbyte[], int, int, uint[], CancellationToken)"/>
    /// <param name="decidedOnly">Leave undecided pixels alone: a recolour skipped them, so they still carry the
    /// pass from before (#2264).</param>
    public static void Apply(FractalParameters p, int[] outcomes, int width, int height, uint[] color, CancellationToken ct = default, bool decidedOnly = false)
    {
        if (!Active(p) || ct.IsCancellationRequested) return;
        int n = width * height;
        if (n == 0 || outcomes.Length < n || color.Length < n) return;
        if (!FieldOn(p)) { Overlay(p, outcomes, width, height, color, decidedOnly ? 0 : -1, ct); return; }
        bool entropy = p.BasinField == BasinField.Entropy;
        double[] v = entropy ? BasinMeasures.LocalEntropy(outcomes, width, height, p.BasinWindow, ct)
                             : BasinMeasures.LocalExponent(outcomes, width, height, p.BasinWindow, ct);
        Parallel.For(0, height, y =>
        {
            for (int i = y * width, end = i + width; i < end; i++)
                if (outcomes[i] >= -1) color[i] = ColourAt(entropy ? EntropyValue(v[i]) : ExponentValue(v[i]));
        });
    }

    // #2264 — over the outcome colours: shade by local entropy (Daza et al. 2016), then the boundary line, then
    // the marker. Three outcomes in a window is what a Wada boundary has at every point and every size
    // (Wagemakers, Daza & Sanjuan 2020, arXiv:2005.05923); one window at one size shows where, it is not a proof.
    private static void Overlay(FractalParameters p, int[] outcomes, int width, int height, uint[] color, int from, CancellationToken ct)
    {
        double line = Math.Clamp(p.BasinEdge, 0.0, 1.0), shade = Math.Clamp(p.BasinShade, 0.0, 1.0);
        bool wada = p.BasinWada;
        var kinds = wada ? new byte[width * height] : null;
        double[]? entropy = wada || shade > 0 ? BasinMeasures.LocalEntropy(outcomes, width, height, p.BasinWindow, ct, kinds) : null;
        bool[]? edge = line > 0 ? BasinMeasures.Edges(outcomes, width, height, p.BasinEdgeWidth) : null;
        double ln2 = Math.Log(2.0);
        Parallel.For(0, height, y =>
        {
            for (int i = y * width, end = i + width; i < end; i++)
            {
                if (outcomes[i] < from) continue;
                if (kinds != null && kinds[i] >= 3) { color[i] = color[i] & 0xFF000000u | WadaRgb; continue; }
                if (shade > 0) color[i] = Mix(color[i], 0, shade * Math.Min(1.0, entropy![i] / ln2));
                if (edge != null && edge[i]) color[i] = Mix(color[i], EdgeRgb, line);
            }
        });
    }

    // `t` of the way from an ARGB colour to an RGB one; the alpha stays.
    private static uint Mix(uint argb, uint rgb, double t)
    {
        uint C(int shift) => (uint)Math.Round(((argb >> shift) & 0xFF) * (1 - t) + ((rgb >> shift) & 0xFF) * t) << shift;
        return argb & 0xFF000000u | C(16) | C(8) | C(0);
    }

    /// <summary>The outcomes of the frame <paramref name="calc"/> last drew (>= 0 an outcome, -1 undecided,
    /// lower not a launch) with its size, or null when it has none.</summary>
    public static (int[] Outcomes, int Width, int Height)? OutcomesOf(object? calc, FractalType type, FractalParameters p)
    {
        if (calc is not FracturingFog.Interefaces.IFractalCalculator c) return null;
        if (!BasinFieldFamilies.Has(type, p)) return null;
        int[]? roots = calc switch
        {
            NewtonCalculator x => x.BasinBuffer,
            HalleyCalculator x => x.BasinBuffer,
            SecantCalculator x => x.BasinBuffer,
            _ => null,
        };
        sbyte[]? gates = calc switch
        {
            ChaoticBilliardCalculator x => x.GateBuffer,
            BlackHoleShadowCalculator x => x.FateBuffer,
            HenonHeilesCalculator x => x.ExitBuffer,
            ThreeBodyCalculator x => x.GateBuffer,
            SpinningBinaryCalculator x => x.GateBuffer,
            MixmasterCalculator x => x.GateBuffer,
            MagnetisedBlackHoleCalculator x => x.GateBuffer,
            BlackHoleRingCalculator x => x.GateBuffer,
            UserPotentialCalculator x => x.GateBuffer,
            UserHamiltonianCalculator x => x.GateBuffer,
            UserSystemCalculator x => x.GateBuffer,
            UserEquationCalculator x => x.RootBuffer,
            MirrorSpheresCalculator x => x.GateBuffer,
            _ => null,
        };
        int n = c.Width * c.Height;
        if (roots != null) return roots.Length == n ? (Array.ConvertAll(roots, k => Math.Max(k, -1)), c.Width, c.Height) : null;
        return gates != null && gates.Length == n ? (Array.ConvertAll(gates, g => (int)g), c.Width, c.Height) : null;
    }

    /// <summary>The measures of the frame <paramref name="calc"/> last drew, or null when it has no outcomes.</summary>
    public static BasinStats? StatsOf(object? calc, FractalType type, FractalParameters p)
        => OutcomesOf(calc, type, p) is { } o && Array.Exists(o.Outcomes, k => k >= -1) ? BasinMeasures.Measure(o.Outcomes, o.Width, o.Height) : null;
}
