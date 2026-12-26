// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Rendering/Lighting/PhysicalHeight.cs (#2282)
//
// Relief height from a physical field: the potential a physics family moves in, or the time its
// trajectories take. The other height sources are counts of 0 and up; a potential has a sign, a
// reference level (the top of a pass, the bottom of a well) and usually a pole (-1/r at a mass,
// a cubic wall). So the field is not sent through the count pipeline (log(1 + h), then the 60th
// percentile as ground). It is mapped here instead:
//
//     u = (U - reference) / unit,   g(u) = u, sign(u)(sqrt(1 + |u|) - 1) or sign(u) log(1 + |u|)
//     height = FullHeight (g(U clamped to [min, max]) - g(min)) / (g(max) - g(min))
//
// with g picked by the relief's Height curve. The log form is the bi-symmetric log transform of
// J. B. W. Webber, Meas. Sci. Technol. 24 (2013) 027001 (Docs/Resources-Bibliography.md,
// webber-2013). The curve is smooth through the reference level,
// so a saddle or a well bottom there keeps its shape while the pole is compressed.
//
// The result is stored negative (-1 - height), which no count field is, so the pre-pass can tell
// a physical field from the smooth height a refused field falls back to (IsEncoded / Decode).

using System;
using System.Threading.Tasks;

using FracturingFog.Models;

namespace FracturingFog.Rendering.Lighting;

/// <summary>#2282 — a per-pixel physical quantity over a calculator's frame, with the limits and the
/// scale that are natural for it. NaN limits are measured from the values.</summary>
public sealed class PhysicalField
{
    /// <summary>One value per pixel; NaN where the quantity is not defined (drawn on the ground).
    /// ±infinity is allowed and lands on a limit.</summary>
    public required double[] Values { get; init; }
    /// <summary>Automatic limits under the Linear curve; the other curves reach further (<see cref="PhysicalHeight.Widen"/>).</summary>
    public double Min { get; init; } = double.NaN;
    public double Max { get; init; } = double.NaN;
    /// <summary>The level the curve is centred on, and the distance from it that counts as one.</summary>
    public double Reference { get; init; } = double.NaN;
    public double Unit { get; init; } = double.NaN;

    /// <summary>A field from a formula of the pixel index.</summary>
    public static double[] Fill(int n, Func<int, double> value)
    {
        var v = new double[n];
        Parallel.For(0, (n + 4095) / 4096, b =>
        {
            for (int i = b * 4096, e = Math.Min(n, i + 4096); i < e; i++) v[i] = value(i);
        });
        return v;
    }

    /// <summary>The time field behind a smooth buffer: the buffer itself, or exp(s) - 1 where it holds
    /// log(1 + time). Pixels without a time (0) are undefined.</summary>
    public static PhysicalField FromTime(float[] smooth, int n, bool logTime)
        => new() { Values = Fill(n, i => smooth[i] > 0f ? (logTime ? Math.Exp(smooth[i]) - 1.0 : smooth[i]) : double.NaN), Min = 0.0, Reference = 0.0 };
}

/// <summary>#2282 — maps a <see cref="PhysicalField"/> to relief heights.</summary>
public static class PhysicalHeight
{
    /// <summary>The height of the upper limit (as the Distance source's plateau).</summary>
    public const float FullHeight = ReliefHeightField.DistanceHeight;

    /// <summary>How much further than the Linear curve's automatic limits the curve reaches from the reference level.</summary>
    public static double Widen(HeightCurve2D curve) => curve switch { HeightCurve2D.Linear => 1.0, HeightCurve2D.Sqrt => 4.0, _ => 10.0 };

    /// <summary>The curve about the reference level (odd, slope 1 or 1/2 at 0).</summary>
    public static double Curve(HeightCurve2D curve, double u) => curve switch
    {
        HeightCurve2D.Linear => u,
        HeightCurve2D.Sqrt => Math.Sign(u) * (Math.Sqrt(1.0 + Math.Abs(u)) - 1.0),
        _ => Math.Sign(u) * Math.Log(1.0 + Math.Abs(u)),
    };

    /// <summary>The encoded height of <paramref name="f"/> under the relief settings of <paramref name="p"/>, or
    /// null when there is nothing to draw (no defined value).</summary>
    public static float[]? Build(PhysicalField f, int n, FractalParameters p, out double min, out double max)
    {
        var curve = p.Relief2DHeightCurve;
        double refer = f.Reference, unit = f.Unit;
        min = f.Min; max = f.Max;
        bool natural = double.IsFinite(min) && double.IsFinite(max);
        double widen = Widen(curve);
        double qLo = double.NaN, qHi = double.NaN;
        if (!natural || !double.IsFinite(refer) || !double.IsFinite(unit))
        {
            var s = Sample(f.Values, n);
            if (s.Length == 0) return null;
            double tail = curve == HeightCurve2D.Linear ? 0.02 : 0.005;
            qLo = Quantile(s, tail); qHi = Quantile(s, 1.0 - tail);
            if (!double.IsFinite(refer)) refer = Quantile(s, 0.5);
            if (!double.IsFinite(unit))
                unit = f.Min == refer ? Quantile(s, 0.5) - refer                      // a time: its median
                                      : 0.5 * (Quantile(s, 0.75) - Quantile(s, 0.25));   // a potential: half the middle half
        }
        // A measured limit is used as it is; a natural one reaches further under a curve that compresses.
        min = double.IsFinite(min) ? refer + widen * (min - refer) : qLo;
        max = double.IsFinite(max) ? refer + widen * (max - refer) : qHi;

        double a = p.Relief2DPhysicalMin, b = p.Relief2DPhysicalMax;
        if (!p.Relief2DPhysicalAutoLimits && double.IsFinite(a) && double.IsFinite(b) && a != b)
            (min, max) = a < b ? (a, b) : (b, a);
        if (!(max > min)) { double pad = Math.Max(1e-12, Math.Abs(min) * 1e-9); min -= pad; max += pad; }   // a constant field: half height
        if (!(unit > (max - min) * 1e-6)) unit = (max - min) / 20.0;

        double lo = min, hi = max, r = refer, inv = 1.0 / unit;
        double gLo = Curve(curve, (lo - r) * inv), scale = FullHeight / (Curve(curve, (hi - r) * inv) - gLo);
        bool flip = p.Relief2DPhysicalInvert;
        var values = f.Values;
        var outp = new float[n];
        Parallel.For(0, (n + 4095) / 4096, block =>
        {
            for (int i = block * 4096, e = Math.Min(n, i + 4096); i < e; i++)
            {
                double v = values[i];
                double h = 0.0;
                if (!double.IsNaN(v))
                {
                    h = Math.Clamp((Curve(curve, (Math.Clamp(v, lo, hi) - r) * inv) - gLo) * scale, 0.0, FullHeight);
                    if (flip) h = FullHeight - h;
                }
                outp[i] = (float)(-1.0 - h);
            }
        });
        return outp;
    }

    /// <summary>True when <paramref name="height"/> holds heights encoded by <see cref="Build"/> or
    /// <see cref="OnGround"/>.</summary>
    public static bool IsEncoded(float[] height, FractalParameters p)
        => (p.Relief2DHeightSource == ReliefHeightSource.Physical || p.BilliardRaysDiskRelief) && height.Length > 0 && height[0] <= -1f;

    /// <summary>#1532 — a height field whose ground is 0 as it stands, encoded with the curve applied. The
    /// pre-pass otherwise measures the ground (the 60th percentile of the heights above 0), which for raised
    /// disks that fill much of the view lies half way up the disks and cuts them off.</summary>
    public static float[] OnGround(float[] height, int n, HeightCurve2D curve)
    {
        var o = new float[n];
        for (int i = 0; i < n; i++)
            o[i] = (float)(-1.0 - (height[i] > 0f ? Curve(curve, height[i]) : 0.0));
        return o;
    }

    /// <summary>The plain heights (0 = ground, <see cref="FullHeight"/> = the upper limit).</summary>
    public static float[] Decode(float[] height, int n)
    {
        var h = new float[n];
        for (int i = 0; i < n; i++) h[i] = Math.Max(0f, -1f - height[i]);
        return h;
    }

    // Up to 65,536 finite values, evenly spaced over the frame, sorted.
    private static double[] Sample(double[] values, int n)
    {
        int step = Math.Max(1, n / 65536) | 1;   // odd: no fixed column on an even width
        var s = new double[n / step + 1];
        int k = 0;
        for (int i = 0; i < n; i += step) if (double.IsFinite(values[i])) s[k++] = values[i];
        Array.Resize(ref s, k);
        Array.Sort(s);
        return s;
    }

    private static double Quantile(double[] sorted, double q)
        => sorted[(int)Math.Clamp(Math.Round(q * (sorted.Length - 1)), 0, sorted.Length - 1)];
}
