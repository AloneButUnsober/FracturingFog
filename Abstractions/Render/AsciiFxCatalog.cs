// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2499 — the ASCII effects as a table: groups, names, and the value of each with its range. The FX panel is made
// from it, and the terminal FX panel (#72, board 61) is to be.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace FracturingFog.Imaging
{
    /// <summary>One row of the FX panel. <paramref name="Switch"/> and <paramref name="Value"/> are properties of
    /// <see cref="AsciiFxSettings"/>. A row with <paramref name="Under"/> is a setting of those effects, not one of its own.</summary>
    public sealed record AsciiFxEffect(string Group, string? Switch, string Name, string Hint = "",
        string? Value = null, double Min = 0, double Max = 1, double Step = 0.05, params string[] Under)
    {
        public bool IsEffect => Under.Length == 0;

        /// <summary>The value takes whole numbers.</summary>
        public bool Whole => Value != null && Prop(Value).PropertyType == typeof(int);

        public bool IsOn(AsciiFxSettings fx) => Switch != null && (bool)Prop(Switch).GetValue(fx)!;

        internal static PropertyInfo Prop(string name)
            => typeof(AsciiFxSettings).GetProperty(name) ?? throw new ArgumentException($"no ASCII FX setting '{name}'");
    }

    public static class AsciiFxCatalog
    {
        public static IReadOnlyList<string> Groups { get; } = ["Glyph", "Colour", "Spatial", "Structural", "Transitions"];

        public static IReadOnlyList<AsciiFxEffect> Rows { get; } =
        [
            new("Glyph", "Breathe", "Breathe", "density pulse"),
            new("Glyph", "RampScroll", "Ramp scroll", "shimmer", "RampScrollSpeed", 0.5, 12, 0.5),
            new("Glyph", "Grain", "Grain", "glyph jitter", "GrainAmount"),
            new("Glyph", "CharsetSwap", "Charset swap"),

            new("Colour", "HueCycle", "Hue cycle", "degrees per second", "HueCycleDegPerSec", 5, 180, 5),
            new("Colour", "Saturate", "Saturate", "", "SaturateMid", 0, 2.5, 0.1),
            new("Colour", "Monochrome", "Monochrome tint"),
            new("Colour", "Invert", "Invert"),
            new("Colour", "Solarize", "Solarize"),
            new("Colour", "Quantize", "Quantize", "posterize, levels", "QuantizeLevels", 2, 12, 1),
            new("Colour", "QuantizeTerminal16", "Snap to ANSI-16", Under: "Quantize"),
            new("Colour", "Dither", "Dither"),
            new("Colour", "Duotone", "Duotone wash"),
            new("Colour", "Plasma", "Plasma / fire", "", "PlasmaStrength"),

            new("Spatial", "ChromaticAberration", "Chromatic aberration"),
            new("Spatial", "Wave", "Wave / ripple", "", "WaveAmplitude", 0, 8, 0.5),
            new("Spatial", "Drift", "Drift"),
            new("Spatial", "Twist", "Twist swirl", "", "TwistStrength", 0, 4, 0.1),
            new("Spatial", "Glitch", "Glitch burst", "", "GlitchIntensity"),
            new("Spatial", "Bloom", "Bloom / glow", "", "BloomStrength", 0, 2, 0.05),
            new("Spatial", "Edge", "Edge / contour"),

            new("Structural", "MatrixRain", "Matrix rain", "density", "MatrixRainDensity", 0.1, 1, 0.05),
            new("Structural", "Particles", "Particles (snow)", "how many", "ParticleCount", 10, 200, 5),
            new("Structural", "Vignette", "Vignette", "", "VignetteStrength"),
            new("Structural", "CrtFull", "CRT full", "barrel + phosphor"),
            new("Structural", "Crt", "CRT scanlines"),

            new("Transitions", "Typewriter", "Typewriter reveal"),
            new("Transitions", "Dissolve", "Dissolve reveal"),
            new("Transitions", null, "Reveal time", "seconds", "TransitionSeconds", 0.3, 8, 0.1, "Typewriter", "Dissolve"),
            new("Transitions", "Trails", "Frame trails / echo", "how long they stay", "TrailDecay", 0, 0.98, 0.02),
        ];

        /// <summary>How many effects there are; settings of an effect do not count.</summary>
        public static int EffectCount { get; } = Rows.Count(r => r.IsEffect);

        /// <summary>Brings the values into their ranges: a file may hold anything.</summary>
        public static void Clamp(AsciiFxSettings fx)
        {
            foreach (var r in Rows)
            {
                if (r.Value == null) continue;
                var p = AsciiFxEffect.Prop(r.Value);
                double v = Convert.ToDouble(p.GetValue(fx)), to = Math.Clamp(v, r.Min, r.Max);
                if (v != to) p.SetValue(fx, r.Whole ? (object)(int)Math.Round(to) : to);
            }
            if (string.IsNullOrEmpty(fx.SwapRamp)) fx.SwapRamp = new AsciiFxSettings().SwapRamp;
        }
    }
}
