// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// OutcomePainter.cs (#2261)
//
// The colour pass the physics families share: one per frame, one call per traced pixel. In order:
//   • a theme that reads the outcome record (IOutcomeColorMap, #2261) colours every outcome itself;
//   • a categorical (billiard) theme gets the fate, the family's drive as bounces and its 0..1 time;
//   • a channel other than the fate (PhysicsColourBy, #2262: time, steps, final angle) goes through the
//     active palette, or, with PhysicsShadeFates, becomes brightness stripes on the fate's colour;
//   • a chaos indicator (#2149: MEGNO, FLI, FTLE; #2234: the launch plane's FTLE, a Lyapunov exponent) has its own fixed scale (ChaosColours); a frame that did not
//     compute it (a view without the tangent equations) keeps the fate colours;
//   • the Lagrangian descriptor (#2263) goes through the palette as the time does, launches without a fate
//     too; a family that has none keeps the fate colours;
//   • else no fate = the theme's interior colour, a fate = its Okabe-Ito colour (BilliardColorHelper)
//     times the family's shade (darker for later outcomes); CategoryColors (#2267) replaces a fate's
//     colour, over a categorical theme too, and CategoryShade the strength of the shade.
// Pixels that are not launches never get here: the calculator paints those itself.

using System;

using FracturingFog.Interefaces;
using FracturingFog.Scattering;

namespace FracturingFog.Models;

/// <summary>#2262 — how a physics family colours its outcomes: the shared region params, sanitised.</summary>
/// <param name="Lagrangian">#2263 — the region, when the family measures the Lagrangian descriptor.</param>
public readonly record struct OutcomeColouring(PhysicsColourBy By, bool ShadeFates, double Scale, int AngleState, int Exponent = 1, FractalParameters? Lagrangian = null)
{
    public static OutcomeColouring From(FractalParameters p, bool lagrangian = false) => new(
        Enum.IsDefined(p.PhysicsColourBy) ? p.PhysicsColourBy : PhysicsColourBy.Fate, p.PhysicsShadeFates,
        double.IsFinite(p.PhysicsChannelScale) ? Math.Clamp(p.PhysicsChannelScale, 0.01, 100.0) : 1.0,
        Math.Clamp(p.PhysicsAngleState, 0, OutcomeVector.Length - 1), ChaosColours.Exponent(p), lagrangian ? p : null);
}

public sealed class OutcomePainter
{
    private readonly IOutcomeColorMap? _outcome;
    private readonly IBilliardColorMap? _billiard;
    private readonly IColorMap _map;
    private readonly OutcomeColouring _c;
    private readonly CategoryColours _cat;
    private readonly uint _none;
    private readonly TwoChannelFrame? _two;   // #2266
    private readonly ChaosIndicator _chaos;   // #2149
    private readonly LagrangianView _lagrangian;   // #2263

    /// <summary>Set up a frame's colours (also sets the theme's MaxIterations). With <paramref name="pixels"/>
    /// (the frame's size) an equalising two-channel theme works too: pass <see cref="Paint"/> the pixel and
    /// call <see cref="Finish"/> after the last one.</summary>
    public OutcomePainter(IColorMap map, int maxIterations, OutcomeColouring colouring = default, CategoryColours categories = default,
                          int pixels = 0)
    {
        ArgumentNullException.ThrowIfNull(map);
        _map = map;
        _c = colouring;
        _cat = categories;
        map.MaxIterations = maxIterations;
        _outcome = map as IOutcomeColorMap;
        _billiard = map as IBilliardColorMap;
        _none = map.InSetColor | 0xFF000000u;
        _two = pixels > 0 ? TwoChannelFrame.For(map, pixels) : null;
        _chaos = ChaosColours.Of(colouring.By);
        _lagrangian = LagrangianColours.Of(colouring.By);
        Wants = ChaosWants.For(_chaos, colouring.Exponent, map);
        if (colouring.Lagrangian is { } p) Wants = Wants.AndLagrangian(_lagrangian, map, p);   // #2263
    }

    /// <summary>#2149 — the frame's colours read a chaos indicator: trace the tangent vector along.</summary>
    public bool NeedsChaos => Wants.Tangent;

    /// <summary>#2234 — which of them.</summary>
    public ChaosWants Wants { get; }

    /// <summary>#2149 — this thread's tangent trace, cleared, for the next launch (null: not needed).</summary>
    public ChaosTrace? Chaos() => Wants.Trace();

    /// <summary>One outcome's colour. <paramref name="bounces"/> of <paramref name="maxBounces"/> and
    /// <paramref name="path"/> are what a billiard theme sees; <paramref name="shade"/> is the brightness
    /// of the built-in fate colours. <paramref name="angle"/> (radians) is the family's final angle.</summary>
    public uint Paint(in OutcomeSample s, int bounces, int maxBounces, float path, float shade, double angle = double.NaN, int idx = -1)
    {
        if (_outcome != null)
        {
            var o = WithAngle(in s, angle);
            if (idx >= 0) _two?.Record(idx, in o);
            return Outcome(_outcome, in o);
        }
        if (_chaos != ChaosIndicator.None && s.HasChaos)
            return ChaosColours.Paint(_chaos, ChaosOf(in s), _c.Scale, _c.ShadeFates, s.Fate, s.FateCount,
                                      _cat.Has(s.Fate) ? null : _billiard, _cat.Base(s.Fate, BilliardColorHelper.GateColor(s.Fate)), _none, _c.Exponent);
        if (_lagrangian != LagrangianView.None && LagrangianColours.Value(_lagrangian, s.LagrangianForward, s.LagrangianBackward) is var m
            && s.HasLagrangian && !double.IsNaN(m))   // #2263
            return LagrangianColours.Paint(m, _c.Scale, _c.ShadeFates, s.Fate, s.FateCount,
                                           _cat.Has(s.Fate) ? null : _billiard, _map, _cat.Base(s.Fate, BilliardColorHelper.GateColor(s.Fate)), _none);
        if (_c.By != PhysicsColourBy.Fate && _chaos == ChaosIndicator.None && _lagrangian == LagrangianView.None)
        {
            double raw = _c.By switch
            {
                PhysicsColourBy.Time => Math.Log(1.0 + Math.Max(0.0, s.Time)),
                PhysicsColourBy.Steps => Math.Log(1.0 + Math.Max(0, s.Steps)),
                _ => Turn(angle),
            };
            return Channel(s.Fate, s.FateCount, raw, _c.Scale, _c.By == PhysicsColourBy.FinalAngle, _c.ShadeFates,
                           _cat.Has(s.Fate) ? null : _billiard, _map, _cat.Base(s.Fate, BilliardColorHelper.GateColor(s.Fate)), _none);
        }
        if (_billiard != null && !_cat.Has(s.Fate))   // #2267: a category's own colour wins over the theme
            return unchecked((uint)_billiard.MapBilliard(s.Fate, s.FateCount, bounces, maxBounces, path)) | 0xFF000000u;
        if (s.Fate < 0) return _none;
        return unchecked((uint)BilliardColorHelper.Shade(_cat.Base(s.Fate, BilliardColorHelper.GateColor(s.Fate)), _cat.Shade(shade))) | 0xFF000000u;
    }

    /// <summary>#2266 — colour the frame's pixels again now that all of them are known (an equalising
    /// two-channel theme); nothing otherwise.</summary>
    public void Finish(uint[] color) => _two?.Finish(color);

    /// <summary>#2266 — the outcome with the family's final angle (radians; not a number = it has none).</summary>
    public static OutcomeSample WithAngle(in OutcomeSample s, double angle)
    {
        var o = s;
        o.HasAngle = double.IsFinite(angle);
        o.Angle = o.HasAngle ? angle : 0.0;
        return o;
    }

    /// <summary>#1924 — palette units per unit of a channel's raw value (times the channel scale).</summary>
    public const double ChannelPaletteScale = 24.0;

    /// <summary>#2262 — bands of the Categorical themes' second drive per unit of a channel (a quarter
    /// turn of an angle), and the most bands reported.</summary>
    public const int BandsPerUnit = 4, MaxBands = 64;

    /// <summary>#2262 — the band a raw channel value falls in: what a categorical theme gets as its bounce
    /// count, so Bounce cyclic draws bands and Bounce shade darkens with the channel.</summary>
    public static int Band(double raw, double scale)
        => double.IsFinite(raw) ? (int)Math.Clamp(Math.Floor(BandsPerUnit * raw * scale), 0, MaxBands) : 0;

    /// <summary>#2262 — an angle in radians as a turn in [0, 1); NaN when it is not a number.</summary>
    public static double Turn(double radians)
    {
        double t = radians / (2.0 * Math.PI);
        t -= Math.Floor(t);
        return t >= 1.0 ? 0.0 : t;
    }

    /// <summary>#2262 — a channel's colour. <paramref name="raw"/> is the unscaled value (an angle: turns).
    /// With <paramref name="shadeFates"/> the fate keeps its colour <paramref name="fateRgb"/> and the
    /// channel sets the brightness (<see cref="ShadedFate"/>); else a value goes through the active palette
    /// and an angle through the Phase Wheel (#1591), which closes after one turn whatever the theme is. An
    /// angle repeats a whole number of times per turn (the rounded scale), so it never shows a seam, and it
    /// colours the launches with no fate too; the other channels leave those <paramref name="none"/>.</summary>
    public static uint Channel(int fate, int fateCount, double raw, double scale, bool isAngle, bool shadeFates,
                               IBilliardColorMap? billiard, IColorMap map, int fateRgb, uint none)
    {
        none |= 0xFF000000u;
        if (!double.IsFinite(raw)) return none;
        if (isAngle) scale = Math.Max(1.0, Math.Round(scale));
        if (shadeFates)
            return ShadedFate(fate, fateCount, raw * (ChannelPaletteScale * scale), Band(raw, scale), MaxBands, billiard, fateRgb, none);
        if (isAngle) return PhaseWheelBlueAmberMap.ColorAt(raw * scale);
        return fate < 0 ? none : PaletteColour(map, raw * (ChannelPaletteScale * scale));
    }

    /// <summary>#1924, shared since #2262 — "hue = fate, brightness = channel": the fate's colour
    /// <paramref name="fateRgb"/> with a triangle-wave brightness in <paramref name="v"/> (one cycle per
    /// <see cref="ChannelPaletteScale"/> palette units), so stripes follow the channel's level sets. A
    /// billiard theme gets the fate, <paramref name="bounces"/> and the place in the cycle.</summary>
    public static uint ShadedFate(int fate, int fateCount, double v, int bounces, int maxBounces,
                                  IBilliardColorMap? billiard, int fateRgb, uint none)
    {
        if (fate < 0) return none | 0xFF000000u;
        double t = double.IsFinite(v) ? v / ChannelPaletteScale : 0.0;
        double frac = t - Math.Floor(t);
        float bright = (float)(0.3 + 0.7 * (1.0 - Math.Abs(2.0 * frac - 1.0)));
        if (billiard != null)
            return unchecked((uint)billiard.MapBilliard(fate, fateCount, bounces, maxBounces, Math.Clamp((float)frac, 0f, 1f))) | 0xFF000000u;
        return unchecked((uint)BilliardColorHelper.Shade(fateRgb, bright)) | 0xFF000000u;
    }

    /// <summary>#1924 — <paramref name="v"/> palette units through <paramref name="map"/>. The third
    /// Map argument is the iteration cap (a value at or past it is "in set" for escape-time
    /// palettes; S1 passed the value itself, so every palette drew the interior colour), so values
    /// wrap below <see cref="IColorMap.MaxIterations"/> instead.</summary>
    public static uint PaletteColour(IColorMap map, double v)
    {
        int max = Math.Max(2, map.MaxIterations);
        double w = Math.Max(0.0, v) % (max - 1);
        return unchecked((uint)map.Map((float)w, 0f, max)) | 0xFF000000u;
    }

    /// <summary>#2261 — an outcome theme's colour, opaque.</summary>
    public static uint Outcome(IOutcomeColorMap map, in OutcomeSample s)
        => unchecked((uint)map.MapOutcome(in s)) | 0xFF000000u;

    /// <summary>#2261 — the outcome record of a built-in family: no classify rule, monitors or declared
    /// energy (those inputs read 0). <paramref name="state"/> is the final state; <paramref name="chaos"/> the
    /// chaos indicators when the frame computed them (#2149).</summary>
    public static OutcomeSample Sample(int fate, int fateCount, double time, double timeNorm, int steps, ReadOnlySpan<double> state,
                                       ChaosValues? chaos = null)
        => WithChaos(new()
        {
            Fate = fate, FateCount = fateCount, Time = time, TimeNorm = timeNorm, Steps = steps,
            StateCount = state.Length, State = OutcomeVector.From(state),
        }, chaos);

    /// <summary>#2149 — the outcome with its chaos indicators (null: the frame did not compute them).</summary>
    public static OutcomeSample WithChaos(OutcomeSample s, ChaosValues? chaos)
    {
        s.HasChaos = chaos is { HasIndicators: true };
        s.HasLagrangian = chaos is { } l && !double.IsNaN(l.LagrangianForward);   // #2263
        (s.LagrangianForward, s.LagrangianBackward) = s.HasLagrangian ? (chaos!.Value.LagrangianForward, chaos.Value.LagrangianBackward) : (0, 0);
        (s.Megno, s.Fli, s.Ftle) = chaos is { } c ? (c.Megno, c.Fli, c.Ftle) : (0, 0, 0);
        s.FtleMax = 0; s.Lyapunov = default; s.LyapunovCount = 0; s.LyapunovSum = 0;   // #2234
        if (chaos is { } v)
        {
            s.FtleMax = v.FtlePlane; s.Lyapunov = v.Exponents; s.LyapunovCount = v.ExponentCount; s.LyapunovSum = v.ExponentSum;
        }
        return s;
    }

    /// <summary>#2234 — the indicators a sample carries.</summary>
    private static ChaosValues ChaosOf(in OutcomeSample s) => new(s.Megno, s.Fli, s.Ftle)
    {
        FtlePlane = s.FtleMax, Exponents = s.Lyapunov, ExponentCount = s.LyapunovCount, ExponentSum = s.LyapunovSum,
    };
}
