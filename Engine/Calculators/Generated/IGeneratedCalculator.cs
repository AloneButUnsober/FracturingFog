// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Rendering;

namespace FracturingFog.Calculators.Generated;

/// <summary>#1811 / #1814 — what every CalcGen calculator, built in or hot-loaded, takes from its host. The
/// generated code reads no FractalParameters; the host hands over the settings that apply.</summary>
public interface IGeneratedCalculator : IFractalCalculator, IAdaptiveAaCalculator, ILiveFrameCalculator
{
    /// <summary>Alpha of in-set pixels, 0..255.</summary>
    int InteriorAlpha { get; set; }

    /// <summary>#1814 — how the supersampling after the frame takes its samples.</summary>
    new AdaptiveAa AdaptiveAa { get; set; }

    /// <summary>#1811 — the equation is a polynomial in z and c, so its in-set area has no holes and
    /// solid-region skipping applies.</summary>
    bool SolidRegionsFit { get; }

    /// <summary>#1811 — skip solid in-set regions (FractalParameters.SolidRegionSkip).</summary>
    bool SolidRegionSkip { get; set; }

    /// <summary>#1811 — decide it per frame (FractalParameters.SolidRegionAuto).</summary>
    bool SolidRegionAuto { get; set; }

    /// <summary>#2127 — how an escaped pixel gets its smooth count (FractalParameters.UserEquationSmoothing).</summary>
    EquationSmoothing Smoothing { get; set; }

    /// <summary>#2129 — runs per pixel, what they are coloured by, and the random seed
    /// (FractalParameters.UserEquationSamples, UserEquationRunColour, UserEquationRandomSeed). Nothing on an
    /// equation without random numbers.</summary>
    int Samples { get; set; }
    EscapeStatistic RunColour { get; set; }
    int RandomSeed { get; set; }

    /// <summary>#1811 — the pixel mask, with what the last frame's solid-region passes did.</summary>
    FrameMask Pass { get; }
}

public static class GeneratedCalculatorSettings
{
    /// <summary>Hand <paramref name="p"/>'s settings to a generated calculator. <paramref name="solidRegions"/>
    /// false for a Compile &amp; Load equation: the User Equation type has no control for the option, and its
    /// headless render (the interpreter) does not take it. The smoothing setting and the runs of a random
    /// equation are the User Equation's: a built-in type keeps its own count.</summary>
    public static void Take(this IGeneratedCalculator c, FractalParameters? p, bool solidRegions = true)
    {
        c.InteriorAlpha = p?.InteriorAlpha ?? 255;
        c.AdaptiveAa = AdaptiveAa.From(p);
        c.SolidRegionSkip = solidRegions && p?.SolidRegionSkip == true;
        c.SolidRegionAuto = p?.SolidRegionAuto ?? true;
        var own = solidRegions ? null : p;
        c.Smoothing = own?.UserEquationSmoothing ?? EquationSmoothing.Auto;   // #2127
        c.Samples = own?.UserEquationSamples ?? 1;   // #2129
        c.RunColour = own?.UserEquationRunColour ?? EscapeStatistic.Fraction;
        c.RandomSeed = own?.UserEquationRandomSeed ?? 0;
    }
}
