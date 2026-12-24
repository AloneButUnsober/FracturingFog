// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// ChaosColours.cs (#2149)
//
// The chaos indicators (Scattering/ChaosIndicators.cs) as colours. Each has one fixed scale, not the
// theme: a value must read the same in every view and beside every fate palette.
//
//   • MEGNO has a meaning at one value, 2 (regular motion), so its scale diverges there: blue below, a pale
//     neutral at 2, amber to dark brown above. Blue and amber are the Okabe-Ito ones, so the two sides stay
//     apart for every kind of colour vision.
//   • FLI and FTLE only grow, from 0: the Cividis map (Nunez, Anderton & Renslow 2018), dark blue to yellow.
//
// All three are unbounded, so a value v above its zero point is placed at v / (v + half), half the scale
// at v = half. Half is a fixed number per indicator (below) divided by the user's channel scale.
// Credits: Docs/Resources-Bibliography.md.

using System;

using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Scattering;

namespace FracturingFog.Models;

/// <summary>#2149 — which indicator a colouring shows.</summary>
public enum ChaosIndicator { None, Megno, Fli, Ftle }

public static class ChaosColours
{
    /// <summary>The MEGNO of regular (quasi-periodic) motion.</summary>
    public const double RegularMegno = 2.0;
    /// <summary>Where the scales are half way, at channel scale 1: MEGNO this far above 2, an FLI of 10 (a
    /// regular orbit's grows like the log of the time, so it stays below that), an FTLE of 0.1.</summary>
    public const double MegnoHalf = 4.0, FliHalf = 10.0, FtleHalf = 0.1;

    /// <summary>The indicator's value.</summary>
    public static double Value(ChaosIndicator which, in ChaosValues v) => which switch
    {
        ChaosIndicator.Megno => v.Megno,
        ChaosIndicator.Fli => v.Fli,
        ChaosIndicator.Ftle => v.Ftle,
        _ => double.NaN,
    };

    /// <summary>The value's place on its scale, 0..1 (MEGNO: 0.5 at 2); NaN for a value that is not a number.</summary>
    public static double Position(ChaosIndicator which, double value, double scale = 1.0)
    {
        if (double.IsNaN(value) || which == ChaosIndicator.None) return double.NaN;
        double half = (which switch { ChaosIndicator.Megno => MegnoHalf, ChaosIndicator.Fli => FliHalf, _ => FtleHalf }) / scale;
        if (which != ChaosIndicator.Megno) return Saturate(value, half);
        double d = value - RegularMegno;
        return d >= 0 ? 0.5 + 0.5 * Saturate(d, half) : 0.5 * Math.Clamp(value / RegularMegno, 0.0, 1.0);
    }

    private static double Saturate(double v, double half)
        => v <= 0 ? 0.0 : double.IsPositiveInfinity(v) ? 1.0 : v / (v + half);

    // The MEGNO scale's stops: position, RGB.
    private static readonly (double At, uint Rgb)[] s_megno =
        { (0, 0x003A5C), (0.25, 0x0072B2), (0.5, 0xF2F2EC), (0.75, 0xE69F00), (1, 0x5A3300) };

    /// <summary>The colour at place <paramref name="t"/> of the indicator's scale, opaque.</summary>
    public static uint ColourAt(ChaosIndicator which, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        if (which != ChaosIndicator.Megno)
        {
            var (r, g, b) = PerceptualRamp.Cividis((float)t);
            return 0xFF000000u | (uint)r << 16 | (uint)g << 8 | b;
        }
        int k = 1;
        while (k < s_megno.Length - 1 && t > s_megno[k].At) k++;
        var (lo, hi) = (s_megno[k - 1], s_megno[k]);
        double f = (t - lo.At) / (hi.At - lo.At);
        uint C(int shift) => (uint)Math.Round(((lo.Rgb >> shift) & 0xFF) * (1 - f) + ((hi.Rgb >> shift) & 0xFF) * f) << shift;
        return 0xFF000000u | C(16) | C(8) | C(0);
    }

    /// <summary>The indicator a colouring shows (<see cref="ChaosIndicator.None"/>: it is not one).</summary>
    public static ChaosIndicator Of(PhysicsColourBy by) => by switch
    {
        PhysicsColourBy.Megno => ChaosIndicator.Megno,
        PhysicsColourBy.Fli => ChaosIndicator.Fli,
        PhysicsColourBy.Ftle => ChaosIndicator.Ftle,
        _ => ChaosIndicator.None,
    };

    public static ChaosIndicator Of(HenonHeilesChannel by) => by switch
    {
        HenonHeilesChannel.Megno => ChaosIndicator.Megno,
        HenonHeilesChannel.Fli => ChaosIndicator.Fli,
        HenonHeilesChannel.Ftle => ChaosIndicator.Ftle,
        _ => ChaosIndicator.None,
    };

    public static ChaosIndicator Of(UserSystemColourBy by) => by switch
    {
        UserSystemColourBy.Megno => ChaosIndicator.Megno,
        UserSystemColourBy.Fli => ChaosIndicator.Fli,
        UserSystemColourBy.Ftle => ChaosIndicator.Ftle,
        _ => ChaosIndicator.None,
    };

    /// <summary>A frame needs the tangent vector: its colouring shows an indicator, or its theme colours
    /// outcomes itself and reads one.</summary>
    public static bool Needed(ChaosIndicator shown, IColorMap map)
        => map is IOutcomeColorMap o ? (o.Needs & OutcomeInputs.Chaos) != 0 : shown != ChaosIndicator.None;

    /// <summary>A launch's colour: the indicator's own scale, which colours launches with no fate too; or,
    /// with <paramref name="shadeFates"/>, the fate's colour <paramref name="fateRgb"/> from dark (no growth) to
    /// bright. A categorical theme then gets the fate, the place on the scale in
    /// <see cref="OutcomePainter.MaxBands"/> bands as its bounces, and the place as its path length.</summary>
    public static uint Paint(ChaosIndicator which, in ChaosValues values, double scale, bool shadeFates, int fate, int fateCount,
                             IBilliardColorMap? billiard, int fateRgb, uint none)
    {
        double t = Position(which, Value(which, in values), scale);
        if (double.IsNaN(t) || (shadeFates && fate < 0)) return none | 0xFF000000u;
        if (!shadeFates) return ColourAt(which, t);
        if (billiard != null)
            return unchecked((uint)billiard.MapBilliard(fate, fateCount, (int)Math.Round(t * OutcomePainter.MaxBands), OutcomePainter.MaxBands, (float)t)) | 0xFF000000u;
        return unchecked((uint)BilliardColorHelper.Shade(fateRgb, Brightness(t))) | 0xFF000000u;
    }

    /// <summary>The brightness an indicator gives a fate's colour (hue = fate, brightness = indicator).</summary>
    public static float Brightness(double t) => (float)(0.3 + 0.7 * Math.Clamp(t, 0.0, 1.0));
}
