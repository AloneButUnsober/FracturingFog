// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/MathPlaneMapBuilder.cs
//
// #2087 (Math Studio, Transform tab) — the matrix presets that build M from one
// number: rotate by theta, scale by s, shear by k, reflect in the line at angle
// theta, project onto the line at angle theta. Infer() reads a matrix back as the
// preset (and value) that makes it, so a recalled region or a demo opens on the
// right chip; anything else is Custom.
//
// These are the standard 2x2 forms (Wikipedia, "Transformation matrix", Examples
// in 2 dimensions: Docs/Resources-Bibliography.md#wikipedia-transformation-matrix);
// the grid-under-a-map presentation follows Sanderson, "Linear transformations and
// matrices" (Docs/Resources-Bibliography.md#sanderson-linear-transformations). Reflection
// in the line at angle theta is [[cos 2theta, sin 2theta], [sin 2theta, -cos 2theta]];
// projection onto it is [[c^2, cs], [cs, s^2]] with c = cos theta, s = sin theta.

using System;

namespace FracturingFog.Models
{
    /// <summary>#2087 — the Transform tab's preset chips.</summary>
    public enum MathPlaneMapPreset { Identity, Rotate, Scale, Shear, Reflect, Projection, Custom }

    /// <summary>The one slider a preset has: its symbol, range, step and starting value.</summary>
    public readonly record struct MathPlaneMapSlider(string Symbol, string Unit, double Min, double Max, double Step, double Default);

    public static class MathPlaneMapBuilder
    {
        /// <summary>Tolerance for <see cref="Infer"/> (matrix entries typed to 3-6 places).</summary>
        public const double Eps = 1e-6;

        /// <summary>The slider of <paramref name="preset"/>, or null (Identity, Custom).</summary>
        public static MathPlaneMapSlider? Slider(MathPlaneMapPreset preset) => preset switch
        {
            MathPlaneMapPreset.Rotate => new("θ", "°", -180, 180, 1, 90),
            MathPlaneMapPreset.Scale => new("s", "", -3, 3, 0.05, 2),
            MathPlaneMapPreset.Shear => new("k", "", -3, 3, 0.05, 1),
            MathPlaneMapPreset.Reflect => new("θ", "°", 0, 180, 1, 0),
            MathPlaneMapPreset.Projection => new("θ", "°", 0, 180, 1, 0),
            _ => null,
        };

        /// <summary>The matrix of <paramref name="preset"/> at <paramref name="value"/>
        /// (degrees for the angle presets). Custom returns the identity.</summary>
        public static Mat2 Build(MathPlaneMapPreset preset, double value)
        {
            double r = value * Math.PI / 180.0;
            switch (preset)
            {
                case MathPlaneMapPreset.Rotate:
                    return Clean(Mat2.Rotation(r));
                case MathPlaneMapPreset.Scale:
                    return new Mat2(value, 0, 0, value);
                case MathPlaneMapPreset.Shear:
                    return new Mat2(1, value, 0, 1);
                case MathPlaneMapPreset.Reflect:
                    return Clean(new Mat2(Math.Cos(2 * r), Math.Sin(2 * r), Math.Sin(2 * r), -Math.Cos(2 * r)));
                case MathPlaneMapPreset.Projection:
                {
                    double c = Math.Cos(r), s = Math.Sin(r);
                    return Clean(new Mat2(c * c, c * s, c * s, s * s));
                }
                default:
                    return Mat2.Identity;
            }
        }

        /// <summary>The preset and value that build <paramref name="m"/>, or Custom (value 0).
        /// Identity wins over the presets it is a case of (rotate 0, scale 1, shear 0).</summary>
        public static (MathPlaneMapPreset Preset, double Value) Infer(Mat2 m)
        {
            static bool Near(double a, double b) => Math.Abs(a - b) <= Eps;
            static double Deg(double rad) => Math.Round(rad * 180.0 / Math.PI, 6);

            if (Near(m.A, 1) && Near(m.B, 0) && Near(m.C, 0) && Near(m.D, 1)) return (MathPlaneMapPreset.Identity, 0);
            if (Near(m.A, 1) && Near(m.C, 0) && Near(m.D, 1)) return (MathPlaneMapPreset.Shear, m.B);
            if (Near(m.B, 0) && Near(m.C, 0) && Near(m.A, m.D)) return (MathPlaneMapPreset.Scale, m.A);
            if (Near(m.A, m.D) && Near(m.B, -m.C) && Near(m.A * m.A + m.C * m.C, 1))
                return (MathPlaneMapPreset.Rotate, Deg(Math.Atan2(m.C, m.A)));
            if (Near(m.A, -m.D) && Near(m.B, m.C) && Near(m.A * m.A + m.B * m.B, 1))
                return (MathPlaneMapPreset.Reflect, Wrap180(Deg(Math.Atan2(m.B, m.A) / 2)));
            if (Near(m.B, m.C) && Near(m.Det, 0) && Near(m.A + m.D, 1) && m.A >= -Eps && m.D >= -Eps)
                return (MathPlaneMapPreset.Projection, Wrap180(Deg(Math.Atan2(2 * m.B, m.A - m.D) / 2)));
            return (MathPlaneMapPreset.Custom, 0);
        }

        // An angle in [0, 180): the line at theta is the line at theta + 180.
        private static double Wrap180(double deg)
        {
            double d = deg % 180;
            if (d < 0) d += 180;
            return Math.Abs(d - 180) <= Eps ? 0 : d;
        }

        // Round away the 1e-17 noise of cos(90 deg) etc., so cells show 0, not 6.1e-17.
        private static Mat2 Clean(Mat2 m)
        {
            static double C(double v) => Math.Abs(v) < 1e-12 ? 0 : v;
            return new Mat2(C(m.A), C(m.B), C(m.C), C(m.D));
        }
    }
}
