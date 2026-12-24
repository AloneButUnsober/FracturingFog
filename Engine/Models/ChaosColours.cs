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
//     #2234: so does the largest FTLE over the launch plane, on the FTLE's scale, so the two compare.
//   • #2234: a Lyapunov exponent (or the sum of the spectrum) has a meaning at 0, so it takes the MEGNO's colours
//     with the pale neutral there: blue = nearby orbits close in on each other, amber = they part.
//
// All of them are unbounded, so a value v above its zero point is placed at v / (v + half), half the scale
// at v = half. Half is a fixed number per indicator (below) divided by the user's channel scale.
// Credits: Docs/Resources-Bibliography.md.

using System;

using FracturingFog.Imaging;
using FracturingFog.Interefaces;
using FracturingFog.Scattering;

namespace FracturingFog.Models;

/// <summary>#2149 — which indicator a colouring shows.</summary>
public enum ChaosIndicator { None, Megno, Fli, Ftle, FtleMax, Lyapunov }

/// <summary>#2234 — what a frame's colours read of a trace beyond its outcome: the tangent vector (#2149), so many
/// Lyapunov exponents, the FTLE of the launch plane.</summary>
public readonly record struct ChaosWants(bool Tangent, int Exponents, bool LaunchPlane)
{
    /// <summary>#2263 — the Lagrangian descriptor to measure beside the orbit (null: none). It needs no tangent vector.</summary>
    public LagrangianSettings? Lagrangian { get; init; }

    /// <summary>#2263 — with the descriptor that <paramref name="view"/> shows, or that a theme colouring outcomes
    /// itself reads.</summary>
    public ChaosWants AndLagrangian(LagrangianView view, IColorMap map, FractalParameters p)
    {
        var (any, back) = map is IOutcomeColorMap o
            ? ((o.Needs & OutcomeInputs.AnyLagrangian) != 0, (o.Needs & OutcomeInputs.LagrangianBackward) != 0)
            : (view != LagrangianView.None, view is LagrangianView.Backward or LagrangianView.Sum);
        return any ? this with { Lagrangian = LagrangianSettings.From(p, back) } : this;
    }

    /// <summary>#2263 — without the measures that need the variational equations (a system has none).</summary>
    public ChaosWants WithoutTangent() => new(false, 0, false) { Lagrangian = Lagrangian };

    /// <summary>For a colouring that shows <paramref name="shown"/> (with <paramref name="exponent"/> of the spectrum, 0 = the
    /// sum), or a theme that colours outcomes itself and reads its own.</summary>
    public static ChaosWants For(ChaosIndicator shown, int exponent, IColorMap map)
    {
        if (map is IOutcomeColorMap o)
            return new((o.Needs & OutcomeInputs.AnyChaos) != 0, o.ExponentsRead, (o.Needs & OutcomeInputs.FtleMax) != 0);
        return new(shown != ChaosIndicator.None,
            shown != ChaosIndicator.Lyapunov || exponent == 1 ? 0 : exponent == 0 ? ScatteringIntegrator.MaxDimension : exponent,
            shown == ChaosIndicator.FtleMax);
    }

    /// <summary>This thread's tangent trace, cleared, for the next launch (null: not needed).</summary>
    public ChaosTrace? Trace()
    {
        if (!Tangent && Lagrangian == null) return null;
        var t = ChaosTrace.ForThread.Clear().Want(Exponents, LaunchPlane);
        return Lagrangian is { } l ? t.WantLagrangian(in l, Tangent) : t;   // #2263
    }

    /// <summary>Why the frame is traced on the CPU (null: the GPU kernels carry all it needs).</summary>
    public string? CpuOnly => Exponents > 0 && LaunchPlane ? "the Lyapunov spectrum and the launch plane's FTLE are measured on the CPU"
        : Exponents > 0 ? "the Lyapunov spectrum is measured on the CPU"
        : LaunchPlane ? "the launch plane's FTLE is measured on the CPU"
        : Tangent && Lagrangian != null ? "the tangent vector and the Lagrangian descriptor are traced together on the CPU" : null;   // #2263
}

public static class ChaosColours
{
    /// <summary>The MEGNO of regular (quasi-periodic) motion.</summary>
    public const double RegularMegno = 2.0;
    /// <summary>Where the scales are half way, at channel scale 1: MEGNO this far above 2, an FLI of 10 (a
    /// regular orbit's grows like the log of the time, so it stays below that), an FTLE of 0.1.</summary>
    public const double MegnoHalf = 4.0, FliHalf = 10.0, FtleHalf = 0.1;

    /// <summary>The indicator's value; <paramref name="exponent"/> of the spectrum for <see cref="ChaosIndicator.Lyapunov"/>.</summary>
    public static double Value(ChaosIndicator which, in ChaosValues v, int exponent = 1) => which switch
    {
        ChaosIndicator.Megno => v.Megno,
        ChaosIndicator.Fli => v.Fli,
        ChaosIndicator.Ftle => v.Ftle,
        ChaosIndicator.FtleMax => v.FtlePlane,
        ChaosIndicator.Lyapunov => v.Exponent(exponent),
        _ => double.NaN,
    };

    /// <summary>The value's place on its scale, 0..1 (MEGNO: 0.5 at 2, an exponent: 0.5 at 0); NaN for a value that is not a number.</summary>
    public static double Position(ChaosIndicator which, double value, double scale = 1.0)
    {
        if (double.IsNaN(value) || which == ChaosIndicator.None) return double.NaN;
        double half = (which switch { ChaosIndicator.Megno => MegnoHalf, ChaosIndicator.Fli => FliHalf, _ => FtleHalf }) / scale;
        if (which == ChaosIndicator.Lyapunov) return value >= 0 ? 0.5 + 0.5 * Saturate(value, half) : 0.5 - 0.5 * Saturate(-value, half);
        if (which != ChaosIndicator.Megno) return Saturate(value, half);
        double d = value - RegularMegno;
        return d >= 0 ? 0.5 + 0.5 * Saturate(d, half) : 0.5 * Math.Clamp(value / RegularMegno, 0.0, 1.0);
    }

    private static double Saturate(double v, double half)
        => v <= 0 ? 0.0 : double.IsPositiveInfinity(v) ? 1.0 : v / (v + half);

    // The diverging scale's stops (MEGNO, exponents): position, RGB.
    private static readonly (double At, uint Rgb)[] s_megno =
        { (0, 0x003A5C), (0.25, 0x0072B2), (0.5, 0xF2F2EC), (0.75, 0xE69F00), (1, 0x5A3300) };

    /// <summary>The colour at place <paramref name="t"/> of the indicator's scale, opaque.</summary>
    public static uint ColourAt(ChaosIndicator which, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        if (which is not (ChaosIndicator.Megno or ChaosIndicator.Lyapunov))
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
        PhysicsColourBy.FtleMax => ChaosIndicator.FtleMax,
        PhysicsColourBy.Lyapunov => ChaosIndicator.Lyapunov,
        _ => ChaosIndicator.None,
    };

    public static ChaosIndicator Of(HenonHeilesChannel by) => by switch
    {
        HenonHeilesChannel.Megno => ChaosIndicator.Megno,
        HenonHeilesChannel.Fli => ChaosIndicator.Fli,
        HenonHeilesChannel.Ftle => ChaosIndicator.Ftle,
        HenonHeilesChannel.FtleMax => ChaosIndicator.FtleMax,
        HenonHeilesChannel.Lyapunov => ChaosIndicator.Lyapunov,
        _ => ChaosIndicator.None,
    };

    public static ChaosIndicator Of(UserSystemColourBy by) => by switch
    {
        UserSystemColourBy.Megno => ChaosIndicator.Megno,
        UserSystemColourBy.Fli => ChaosIndicator.Fli,
        UserSystemColourBy.Ftle => ChaosIndicator.Ftle,
        UserSystemColourBy.FtleMax => ChaosIndicator.FtleMax,
        UserSystemColourBy.Lyapunov => ChaosIndicator.Lyapunov,
        _ => ChaosIndicator.None,
    };

    /// <summary>A frame needs the tangent vector: its colouring shows an indicator, or its theme colours
    /// outcomes itself and reads one.</summary>
    public static bool Needed(ChaosIndicator shown, IColorMap map) => ChaosWants.For(shown, 1, map).Tangent;

    /// <summary>#2234 — the exponent a region asks for: 1..8, or 0 for the sum of the spectrum.</summary>
    public static int Exponent(FractalParameters p) => Math.Clamp(p.PhysicsLyapunovIndex, 0, OutcomeVector.Length);

    /// <summary>A launch's colour: the indicator's own scale, which colours launches with no fate too; or,
    /// with <paramref name="shadeFates"/>, the fate's colour <paramref name="fateRgb"/> from dark (no growth) to
    /// bright. A categorical theme then gets the fate, the place on the scale in
    /// <see cref="OutcomePainter.MaxBands"/> bands as its bounces, and the place as its path length.</summary>
    public static uint Paint(ChaosIndicator which, in ChaosValues values, double scale, bool shadeFates, int fate, int fateCount,
                             IBilliardColorMap? billiard, int fateRgb, uint none, int exponent = 1)
    {
        double t = Position(which, Value(which, in values, exponent), scale);
        if (double.IsNaN(t) || (shadeFates && fate < 0)) return none | 0xFF000000u;
        if (!shadeFates) return ColourAt(which, t);
        if (billiard != null)
            return unchecked((uint)billiard.MapBilliard(fate, fateCount, (int)Math.Round(t * OutcomePainter.MaxBands), OutcomePainter.MaxBands, (float)t)) | 0xFF000000u;
        return unchecked((uint)BilliardColorHelper.Shade(fateRgb, Brightness(t))) | 0xFF000000u;
    }

    /// <summary>The brightness an indicator gives a fate's colour (hue = fate, brightness = indicator).</summary>
    public static float Brightness(double t) => (float)(0.3 + 0.7 * Math.Clamp(t, 0.0, 1.0));
}
