// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Models/MathPlane3DMapBuilder.cs
//
// #2088 (Math Studio 3D, Transform tab) — the 3×3 presets that build M from one
// number, as MathPlaneMapBuilder does for 2D: rotate about x, y or z by θ, scale by s,
// shear by k, reflect in a tilted mirror, and the KIFS fold. Infer() reads a matrix
// back as the preset (and value) that makes it, so a recalled region or a demo opens
// on the right chip; anything else is Custom.
//
// Sources:
//   Rotations about the axes: the "Basic 3D rotations" R_x(θ), R_y(θ), R_z(θ) of
//     Wikipedia, "Rotation matrix" (right-handed, active, premultiplying column
//     vectors: Docs/Resources-Bibliography.md#wikipedia-rotation-matrix). θ = 90° gives
//     MathPlane3DPresets.RotX / RotY / RotZ exactly.
//   Reflect: the reflection through the plane with unit normal N, A = I − 2 N Nᵀ
//     (Wikipedia, "Transformation matrix", Examples in 3 dimensions, Reflection:
//     Docs/Resources-Bibliography.md#wikipedia-transformation-matrix). FF tilts N from
//     the z axis towards x: N = (sin θ, 0, cos θ), so θ = 0 is the mirror in the x-y
//     plane (z → −z, the old "Reflect" chip) and θ = 90° the mirror in the y-z plane.
//   Shear: FF's own 3D extension of the 2D shear [[1, k], [0, 1]] (j leans towards i,
//     the x-z plane fixed); the source pages give no 3D shear.
//   KIFS fold: the linear part of one Sierpinski KIFS step, s · F, where F is the
//     reflection in the plane x + y = 0 (MathPlane3DPresets.SierpinskiFold, its
//     sources cited there) and s the step's scale. s = 1 is the fold alone.

using System;

namespace FracturingFog.Models
{
    /// <summary>#2088 — the 3D Transform tab's preset chips.</summary>
    public enum MathPlane3DMapPreset { Identity, RotateX, RotateY, RotateZ, Scale, Shear, Reflect, KifsFold, Custom }

    public static class MathPlane3DMapBuilder
    {
        /// <summary>Tolerance for <see cref="Infer"/> (matrix entries typed to 3-6 places).</summary>
        public const double Eps = 1e-6;

        /// <summary>The chips' labels, in <see cref="MathPlane3DMapPreset"/> order.</summary>
        public static string LabelOf(MathPlane3DMapPreset p) => p switch
        {
            MathPlane3DMapPreset.RotateX => "Rotate about x",
            MathPlane3DMapPreset.RotateY => "Rotate about y",
            MathPlane3DMapPreset.RotateZ => "Rotate about z",
            MathPlane3DMapPreset.KifsFold => "KIFS fold",
            _ => p.ToString(),
        };

        /// <summary>The slider of <paramref name="preset"/>, or null (Identity, Custom).</summary>
        public static MathPlaneMapSlider? Slider(MathPlane3DMapPreset preset) => preset switch
        {
            MathPlane3DMapPreset.RotateX or MathPlane3DMapPreset.RotateY or MathPlane3DMapPreset.RotateZ
                => new("θ", "°", -180, 180, 1, 90),
            MathPlane3DMapPreset.Scale => new("s", "", -3, 3, 0.05, 2),
            MathPlane3DMapPreset.Shear => new("k", "", -3, 3, 0.05, 1),
            MathPlane3DMapPreset.Reflect => new("θ", "°", 0, 180, 1, 0),
            MathPlane3DMapPreset.KifsFold => new("s", "", 0.25, 3, 0.05, 1),
            _ => null,
        };

        /// <summary>The preset's formula, shown under its slider.</summary>
        public static string Formula(MathPlane3DMapPreset preset) => preset switch
        {
            MathPlane3DMapPreset.Identity => "I: every vector stays put",
            MathPlane3DMapPreset.RotateX => "R_x(θ) = [[1, 0, 0], [0, cos θ, −sin θ], [0, sin θ, cos θ]]",
            MathPlane3DMapPreset.RotateY => "R_y(θ) = [[cos θ, 0, sin θ], [0, 1, 0], [−sin θ, 0, cos θ]]",
            MathPlane3DMapPreset.RotateZ => "R_z(θ) = [[cos θ, −sin θ, 0], [sin θ, cos θ, 0], [0, 0, 1]]",
            MathPlane3DMapPreset.Scale => "s I: every length times s, every volume times s³",
            MathPlane3DMapPreset.Shear => "[[1, k, 0], [0, 1, 0], [0, 0, 1]]: ĵ leans towards î",
            MathPlane3DMapPreset.Reflect => "I − 2 N Nᵀ, N = (sin θ, 0, cos θ): the mirror tilts from x-y (θ = 0) to y-z (θ = 90°)",
            MathPlane3DMapPreset.KifsFold => "s F, F: (x, y, z) → (−y, −x, z), the mirror x + y = 0 of the Sierpinski KIFS",
            _ => "Your own matrix: type in the cells",
        };

        /// <summary>The matrix of <paramref name="preset"/> at <paramref name="value"/>
        /// (degrees for the angle presets). Custom returns the identity.</summary>
        public static Mat3 Build(MathPlane3DMapPreset preset, double value)
        {
            double r = value * Math.PI / 180.0, c = Math.Cos(r), s = Math.Sin(r);
            return preset switch
            {
                MathPlane3DMapPreset.RotateX => Clean(new Mat3(1, 0, 0, 0, c, -s, 0, s, c)),
                MathPlane3DMapPreset.RotateY => Clean(new Mat3(c, 0, s, 0, 1, 0, -s, 0, c)),
                MathPlane3DMapPreset.RotateZ => Clean(new Mat3(c, -s, 0, s, c, 0, 0, 0, 1)),
                MathPlane3DMapPreset.Scale => new Mat3(value, 0, 0, 0, value, 0, 0, 0, value),
                MathPlane3DMapPreset.Shear => new Mat3(1, value, 0, 0, 1, 0, 0, 0, 1),
                // I − 2 N Nᵀ with N = (s, 0, c): [[1 − 2s², 0, −2sc], [0, 1, 0], [−2sc, 0, 1 − 2c²]].
                MathPlane3DMapPreset.Reflect => Clean(new Mat3(1 - 2 * s * s, 0, -2 * s * c, 0, 1, 0, -2 * s * c, 0, 1 - 2 * c * c)),
                MathPlane3DMapPreset.KifsFold => value * MathPlane3DPresets.SierpinskiFold,
                _ => Mat3.Identity,
            };
        }

        /// <summary>The preset and value that build <paramref name="m"/>, or Custom (value 0).
        /// Identity wins over the presets it is a case of (rotate 0, scale 1, shear 0).</summary>
        public static (MathPlane3DMapPreset Preset, double Value) Infer(Mat3 m)
        {
            static bool Near(double a, double b) => Math.Abs(a - b) <= Eps;
            static bool Z(double a) => Math.Abs(a) <= Eps;
            static double Deg(double rad) => Math.Round(rad * 180.0 / Math.PI, 6);

            if (m.IsIdentity || (Near(m.M11, 1) && Near(m.M22, 1) && Near(m.M33, 1) && Z(m.M12) && Z(m.M13)
                                 && Z(m.M21) && Z(m.M23) && Z(m.M31) && Z(m.M32)))
                return (MathPlane3DMapPreset.Identity, 0);
            if (Near(m.M11, 1) && Near(m.M22, 1) && Near(m.M33, 1) && Z(m.M13) && Z(m.M21) && Z(m.M23) && Z(m.M31) && Z(m.M32))
                return (MathPlane3DMapPreset.Shear, m.M12);
            if (Z(m.M12) && Z(m.M13) && Z(m.M21) && Z(m.M23) && Z(m.M31) && Z(m.M32) && Near(m.M11, m.M22) && Near(m.M22, m.M33))
                return (MathPlane3DMapPreset.Scale, m.M11);
            // Rotations: the axis row and column are (1, 0, 0) and the other 2×2 block is a rotation.
            if (Near(m.M11, 1) && Z(m.M12) && Z(m.M13) && Z(m.M21) && Z(m.M31)
                && Near(m.M22, m.M33) && Near(m.M23, -m.M32) && Near(m.M22 * m.M22 + m.M32 * m.M32, 1))
                return (MathPlane3DMapPreset.RotateX, Deg(Math.Atan2(m.M32, m.M22)));
            if (Near(m.M22, 1) && Z(m.M12) && Z(m.M21) && Z(m.M23) && Z(m.M32)
                && Near(m.M11, m.M33) && Near(m.M13, -m.M31) && Near(m.M11 * m.M11 + m.M13 * m.M13, 1))
                return (MathPlane3DMapPreset.RotateY, Deg(Math.Atan2(m.M13, m.M11)));
            if (Near(m.M33, 1) && Z(m.M13) && Z(m.M23) && Z(m.M31) && Z(m.M32)
                && Near(m.M11, m.M22) && Near(m.M12, -m.M21) && Near(m.M11 * m.M11 + m.M21 * m.M21, 1))
                return (MathPlane3DMapPreset.RotateZ, Deg(Math.Atan2(m.M21, m.M11)));
            // Reflect: [[cos 2θ, 0, −sin 2θ], [0, 1, 0], [−sin 2θ, 0, −cos 2θ]].
            if (Near(m.M22, 1) && Z(m.M12) && Z(m.M21) && Z(m.M23) && Z(m.M32)
                && Near(m.M11, -m.M33) && Near(m.M13, m.M31) && Near(m.M11 * m.M11 + m.M13 * m.M13, 1))
                return (MathPlane3DMapPreset.Reflect, Wrap180(Deg(Math.Atan2(-m.M13, m.M11) / 2)));
            // KIFS fold: s · [[0, −1, 0], [−1, 0, 0], [0, 0, 1]], s > 0.
            if (m.M33 > Eps && Z(m.M11) && Z(m.M22) && Z(m.M13) && Z(m.M23) && Z(m.M31) && Z(m.M32)
                && Near(m.M12, -m.M33) && Near(m.M21, -m.M33))
                return (MathPlane3DMapPreset.KifsFold, m.M33);
            return (MathPlane3DMapPreset.Custom, 0);
        }

        // An angle in [0, 180): the mirror at θ is the mirror at θ + 180.
        private static double Wrap180(double deg)
        {
            double d = deg % 180;
            if (d < 0) d += 180;
            return Math.Abs(d - 180) <= Eps ? 0 : d;
        }

        // Round away the 1e-17 noise of cos(90°) etc., so cells show 0, not 6.1e-17.
        private static Mat3 Clean(Mat3 m)
        {
            static double C(double v) => Math.Abs(v) < 1e-12 ? 0 : v;
            return new Mat3(C(m.M11), C(m.M12), C(m.M13), C(m.M21), C(m.M22), C(m.M23), C(m.M31), C(m.M32), C(m.M33));
        }
    }
}
