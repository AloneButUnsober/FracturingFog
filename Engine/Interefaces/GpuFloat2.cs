// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// GpuFloat2.cs — #2030 (foundation F-N): a double as the two-float numbers the fp32x2
// GPU kernels read (Rendering.D3D/Float2KernelSource.cs).

namespace FracturingFog.Rendering
{
    /// <summary>#2030 — two-float ("double-single") packing for the GPU.</summary>
    public static class GpuFloat2
    {
        /// <summary><paramref name="v"/> as high + low: the nearest float and the nearest
        /// float to what is left (48 of the double's 53 bits or more). The low word of a
        /// value that is not finite as a float is 0.</summary>
        public static (float Hi, float Lo) Split(double v)
        {
            float hi = (float)v;
            return (hi, float.IsFinite(hi) ? (float)(v - hi) : 0f);
        }
    }
}
