// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Models/TwoChannelThemes.cs (#2266) — the built-in Bivariate themes. They are ordinary
// DataDrivenBivariate themes, so the Color Theme Editor opens them as they are.

using System.Collections.Generic;

using FracturingFog.Interefaces;

namespace FracturingFog.Models;

public static class TwoChannelThemes
{
    /// <summary>The types that hand a theme their outcome (a fate, a gate, a time).</summary>
    public static bool HasOutcomes(FractalType t)
        => CategoryColourFamilies.Of(t) is not ("" or "roots" or "sectors")
           || t is FractalType.UserSystemBasins or FractalType.UserSystemVolume;

    public static IColorMap BlueAmber() => Make("Two Channels - Blue Amber",
        "Iterations towards blue, distance from the set towards amber. On the physics types: fate and time.", _ => { });

    public static IColorMap Equalised() => Make("Two Channels - Equalised",
        "Two Channels - Blue Amber with both channels spread evenly over the frame, so the whole square of colours is used.",
        d => d.TwoChannelEqualise = true);

    public static IColorMap OrbitTrap() => Make("Two Channels - Orbit Trap",
        "Iterations towards blue, the orbit's distance to a circle towards amber.",
        d => { d.TwoChannelEscape = TwoChannelEscapePair.IterationsTrap; d.TrapShape = OrbitTrapShape.Circle; });

    public static IColorMap HueByLightness() => Make("Two Channels - Hue by Lightness",
        "A blue to amber gradient along the first channel, brighter with the second; both spread evenly over the frame.",
        d => { d.TwoChannelPalette = TwoChannelPaletteMode.GradientByLightness; d.TwoChannelEqualise = true; });

    private static IColorMap Make(string name, string description, System.Action<ColorThemeData> set)
    {
        var d = new ColorThemeData
        {
            Name = name, Category = "Two Channels", Description = description, Kind = ColorThemeKind.Bivariate,
            InterpolationSpace = GradientColorSpace.OkLab,
            Stops = new List<ColorStopData>
            {
                new() { Position = 0f, R = 0x00, G = 0x72, B = 0xB2 },
                new() { Position = 0.5f, R = 0xD9, G = 0xD9, B = 0xD9 },
                new() { Position = 1f, R = 0xE6, G = 0x9F, B = 0x00 },
            },
        };
        set(d);
        return DataDrivenBivariate.Create(d);
    }
}
