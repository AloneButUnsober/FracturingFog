// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LagrangianColours.cs (#2263)
//
// Colours for the Lagrangian descriptor M (Engine/Scattering/LagrangianDescriptor.cs, whose header has
// the definitions, the sources and what a picture of it does not prove). M grows with the window and the
// system's units and has no scale of its own, so it goes through the active palette as the time channels
// do, but ten times as densely: 240 palette units per unit of ln(1 + M), times the channel scale. Over a
// bounded region M often varies by less than a factor of two, and the creases are what there is to see. A launch without a fate has a
// descriptor like any other and gets a colour too.

using System;

using FracturingFog.Interefaces;
using FracturingFog.Scattering;

namespace FracturingFog.Models;

/// <summary>#2263 — which part of the descriptor a colouring shows.</summary>
public enum LagrangianView { None, Forward, Backward, Sum }

public static class LagrangianColours
{
    /// <summary>Palette units per unit of ln(1 + M) at channel scale 1.</summary>
    public const double PaletteUnits = 240.0;

    public static LagrangianView Of(PhysicsColourBy by) => by switch
    {
        PhysicsColourBy.LagrangianForward => LagrangianView.Forward,
        PhysicsColourBy.LagrangianBackward => LagrangianView.Backward,
        PhysicsColourBy.LagrangianSum => LagrangianView.Sum,
        _ => LagrangianView.None,
    };

    public static LagrangianView Of(HenonHeilesChannel by) => by switch
    {
        HenonHeilesChannel.LagrangianForward => LagrangianView.Forward,
        HenonHeilesChannel.LagrangianBackward => LagrangianView.Backward,
        HenonHeilesChannel.LagrangianSum => LagrangianView.Sum,
        _ => LagrangianView.None,
    };

    public static LagrangianView Of(UserSystemColourBy by) => by switch
    {
        UserSystemColourBy.LagrangianForward => LagrangianView.Forward,
        UserSystemColourBy.LagrangianBackward => LagrangianView.Backward,
        UserSystemColourBy.LagrangianSum => LagrangianView.Sum,
        _ => LagrangianView.None,
    };

    /// <summary>The value the view shows: M forward, M backward, or their sum (forward alone where there is no
    /// backward one, as on a map). NaN when it was not measured.</summary>
    public static double Value(LagrangianView view, double forward, double backward) => view switch
    {
        LagrangianView.Forward => forward,
        LagrangianView.Backward => backward,
        LagrangianView.Sum => double.IsNaN(backward) ? forward : forward + backward,
        _ => double.NaN,
    };

    /// <summary>A launch's colour for descriptor <paramref name="value"/>: the palette, or with
    /// <paramref name="shadeFates"/> brightness stripes on its fate's colour (<paramref name="none"/> without one).</summary>
    public static uint Paint(double value, double scale, bool shadeFates, int fate, int fateCount, IBilliardColorMap? billiard,
                             IColorMap map, int fateRgb, uint none)
        => OutcomePainter.Channel(shadeFates ? fate : Math.Max(0, fate), fateCount, Math.Log(1.0 + Math.Max(0.0, value)), scale * (PaletteUnits / OutcomePainter.ChannelPaletteScale),
                                  isAngle: false, shadeFates, billiard, map, fateRgb, none);
}
