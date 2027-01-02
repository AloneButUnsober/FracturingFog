// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// PaletteWarp.cs (#523)
//
// Warp (palette cycling, #249) for every colour theme. The phase is one number of turns,
// GradientColorMap.LivePaletteRotation. How a theme follows it:
//   Palette  a gradient: its lookup table turns (MapNormalized reads the phase).
//   Program  a ColorGen theme that reads `warp`: the theme says what moves.
//   Hue      everything else (HSV formulas, blends of fixed colours, trap images): the hue of the
//            finished pixel turns by the phase. Saturation and value stay, so greys do not move.
//
// The hue turn works on the finished 2D colour buffer, so it needs no recalculation: it costs the
// same at any zoom and keeps the anti-aliasing. Whoever takes a calculator's finished ColorBuffer
// (live upload, poster, batch frame, scene shot) calls Turn once, before relief and grading.

using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Calculators;
using FracturingFog.Explore;
using FracturingFog.Interefaces;
using FracturingFog.ViewState;

namespace FracturingFog.Models;

public enum PaletteWarpKind { Palette, Program, Hue }

public static class PaletteWarp
{
    private static int s_holds;

    /// <summary>The phase in turns; 0 = Warp is off.</summary>
    public static float Phase => GradientColorMap.LivePaletteRotation;

    /// <summary>Set the phase the next frame is coloured with. The live view passes
    /// <paramref name="live"/>: it changes nothing while an export holds the phase.</summary>
    public static void Set(double turns, bool live = false)
    {
        if (live && Volatile.Read(ref s_holds) > 0) return;
        GradientColorMap.LivePaletteRotation = (float)(turns - Math.Floor(turns));
    }

    /// <summary>The phase at <paramref name="seconds"/> of a sequence that starts at
    /// <paramref name="turns"/> and moves <paramref name="rate"/> turns a second.</summary>
    public static double At(double turns, double rate, double seconds) => turns + rate * seconds;

    /// <summary>Keep the live view from moving the phase until disposed: an export's rows and
    /// frames must not be coloured with different phases.</summary>
    public static IDisposable Hold() => new Held();

    private sealed class Held : IDisposable
    {
        private int _open = 1;
        public Held() => Interlocked.Increment(ref s_holds);
        public void Dispose() { if (Interlocked.Exchange(ref _open, 0) == 1) Interlocked.Decrement(ref s_holds); }
    }

    /// <summary>How <paramref name="map"/> follows Warp.</summary>
    public static PaletteWarpKind KindOf(IColorMap map) => map switch
    {
        InterpretedColorMap program => program.ReadsWarp ? PaletteWarpKind.Program : PaletteWarpKind.Hue,
        GradientColorMap gradient => gradient.ColoursFromPalette ? PaletteWarpKind.Palette : PaletteWarpKind.Hue,
        ShiftedColorMap shifted => KindOf(shifted.Inner),
        BlendedColorMap b => KindOf(b.From) == PaletteWarpKind.Hue || KindOf(b.To) == PaletteWarpKind.Hue
            ? PaletteWarpKind.Hue : PaletteWarpKind.Palette,
        _ => PaletteWarpKind.Hue,
    };

    /// <summary>The types that draw their own colours, not the theme's, and a 3D type showing a data
    /// view (normals, depth, …) in place of its picture.</summary>
    public static bool IgnoresTheme(FractalType type, FractalParameters? p)
        => type is FractalType.MathPlane or FractalType.MathPlane3D
        || (p != null && p.Lighting.DebugAov != FracturingFog.Rendering.Lighting.AovView.Beauty && FractalViewState.IsThreeD(type));

    /// <summary>Does the finished picture of this theme and type turn its hue under Warp?</summary>
    public static bool TurnsHue(IColorMap? map, FractalType type, FractalParameters? p)
        => map != null && !IgnoresTheme(type, p) && KindOf(map) == PaletteWarpKind.Hue;

    /// <summary>Turn the first <paramref name="n"/> pixels of a finished frame in place by the current
    /// phase, when its theme is one that turns its hue.</summary>
    public static void Turn(uint[] frame, int n, IColorMap? map, FractalType type, FractalParameters? p)
    {
        if (Phase != 0f && TurnsHue(map, type, p)) TurnHue(frame, frame, n, Phase, map!);
    }

    /// <summary>#2514 — what Warp does to the theme's colour strip: <paramref name="phases"/> strips of
    /// <paramref name="samples"/> colours, one after the other, for the phases 0, 1/phases, … of a turn. Null when the
    /// theme cannot be sampled.</summary>
    public static uint[]? Strips(IColorMap map, int samples, int phases)
    {
        if (Assets.ColorMapStrip.SampleArgb(map, samples) is not { } still) return null;
        bool hue = KindOf(map) == PaletteWarpKind.Hue;
        var all = new uint[samples * phases];
        var one = new uint[samples];
        for (int k = 0; k < phases; k++)
        {
            if (k == 0) one = still;
            else if (hue) TurnHue(still, one = new uint[samples], samples, k / (double)phases, map);
            else if (Assets.ColorMapStrip.SampleArgb(map, samples, k / (float)phases) is { } turned) one = turned;
            else return null;
            one.CopyTo(all, k * samples);
        }
        return all;
    }

    /// <summary>Copy <paramref name="src"/> to <paramref name="dst"/> with every hue turned by
    /// <paramref name="turns"/>. The theme's in-set and out-of-bounds colours stay, as they do when a
    /// gradient turns; so does alpha.</summary>
    public static void TurnHue(uint[] src, uint[] dst, int n, double turns, IColorMap map)
    {
        float six = (float)((turns - Math.Floor(turns)) * 6.0);
        uint inSet = map.InSetColor & 0xFFFFFFu, outside = (map.OutOfBoundsColor ?? map.InSetColor) & 0xFFFFFFu;
        Parallel.ForEach(Partitioner.Create(0, n, Math.Max(4096, n / (Environment.ProcessorCount * 4))), range =>
        {
            uint lastIn = 0, lastOut = 0;   // bands and flat areas repeat their colour
            for (int i = range.Item1; i < range.Item2; i++)
            {
                uint p = src[i], rgb = p & 0xFFFFFFu;
                if (rgb != lastIn)
                {
                    lastIn = rgb;
                    lastOut = rgb == inSet || rgb == outside ? rgb : TurnHue(rgb, six);
                }
                dst[i] = (p & 0xFF000000u) | lastOut;
            }
        });
    }

    // HSV (hexcone: A. R. Smith, "Color Gamut Transform Pairs", SIGGRAPH 1978; see
    // Docs/Resources-Bibliography.md#smith-hsv-1978) hue turn with the largest and smallest channel kept exactly, so saturation and value are too.
    private static uint TurnHue(uint rgb, float sixths)
    {
        int r = (int)(rgb >> 16), g = (int)(rgb >> 8) & 0xFF, b = (int)rgb & 0xFF;
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        if (d == 0) return rgb;
        float h = max == r ? (float)(g - b) / d : max == g ? 2f + (float)(b - r) / d : 4f + (float)(r - g) / d;
        h += sixths;
        if (h < 0f) h += 6f;
        while (h >= 6f) h -= 6f;
        int s = (int)h;
        float f = h - s;
        uint hi = (uint)max, lo = (uint)min, up = (uint)(min + d * f + 0.5f), down = (uint)(max - d * f + 0.5f);
        return s switch
        {
            0 => (hi << 16) | (up << 8) | lo,
            1 => (down << 16) | (hi << 8) | lo,
            2 => (lo << 16) | (hi << 8) | up,
            3 => (lo << 16) | (down << 8) | hi,
            4 => (up << 16) | (lo << 8) | hi,
            _ => (hi << 16) | (lo << 8) | down,
        };
    }
}
