// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Engine/Interefaces/GpuDeepShade.cs
//
// #2028 — a deep-zoom (perturbation) frame coloured on the GPU. The deep kernels leave
// the iteration count and the final z / dz of every pixel in GPU buffers; the calculator
// read those 20 bytes a pixel back (24 with the kernel's smooth count, which it then
// recomputed) and derived the smooth count, distance estimate, normals and colour on the
// CPU. At 4K on a GT 710 and an i5-13420H that was ~100 ms of readback and ~150-210 ms of
// colouring on top of the dispatch. With a theme that has an HLSL palette
// (IGpuHlslPalette) one more, light dispatch over those buffers writes the packed colour,
// and only that comes back.
//
// Everything else keeps its values: the iterations and final z / dz stay on the GPU until
// a CPU reader asks (#1332, GpuDeferredAux), and the smooth count, distance, normals and
// final z buffers are then derived by the same CPU code as before, bit for bit. Only the
// colour is computed in float instead of double, so a channel may differ by a rounding
// step from the CPU's (S2028GpuDeepShadeTests states the bar).
//
// The request goes in through IGpuKernel.DeepShade before a RunPerturb* call; the kernel
// fills in the results. The frame's warp waste (GpuWavefront.WarpWaste, the wavefront
// schedule's hint) and its in-set / late counts (IterationRescue) are counted in the same
// dispatch, or each would read the iterations back.

using System;
using System.Runtime.InteropServices;
using FracturingFog.Interefaces;

namespace FracturingFog.Rendering
{
    public sealed class GpuDeepShade
    {
        /// <summary>The frame's size: a dispatch of another size (the wavefront seed, #1386)
        /// ignores the request.</summary>
        public required int Width { get; init; }
        public required int Height { get; init; }
        public required int MaxIter { get; init; }
        /// <summary>Compiled already (<see cref="IGpuKernel.PrepareDeepShade"/>).</summary>
        public required IGpuHlslPalette Palette { get; init; }
        /// <summary>Receives the packed colours (0xAARRGGBB).</summary>
        public required uint[] ColorDst { get; init; }
        /// <summary>The in-set pixels' colour, from the CPU map (one value per frame).</summary>
        public required uint InSetColor { get; init; }
        /// <summary>The pixel scale the CPU map gets (IColorMapWithPixelScale).</summary>
        public double PixelScale { get; init; }
        /// <summary>The kernel's dz output times 2^this is the dz/dc the CPU map gets, and
        /// the distance it gets is |z| ln|z| over that.</summary>
        public required int DzExp2 { get; init; }
        /// <summary>No distance or normal at or below this |dz output| (the CPU's
        /// |dz/dc| &gt; 1e-10).</summary>
        public double DzMin { get; init; }

        // ── results ─────────────────────────────────────────────────────────

        /// <summary>Set by the kernel: the colours are in <see cref="ColorDst"/>, and the
        /// iterations and final z / dz are pending (<see cref="IGpuKernel.ReadDeferred"/>).</summary>
        public bool Done { get; private set; }
        /// <summary><see cref="GpuWavefront.WarpWaste(ReadOnlySpan{int},int,int)"/> of the frame.</summary>
        public double WarpWaste { get; private set; }
        /// <summary><see cref="IGpuKernel.LastDeferredAnyEscaped"/> of the frame.</summary>
        public bool AnyEscaped { get; private set; }
        /// <summary><see cref="IGpuKernel.LastDeferredCounts"/> of the frame.</summary>
        public (int InSet, int Late) Counts { get; private set; }

        /// <summary>uint words of the shader's counters (gStats).</summary>
        public const int StatWords = 6;

        /// <summary>The kernel's result: the counters, read back.</summary>
        public void Complete(ReadOnlySpan<uint> stats)
        {
            double busy = stats[0] + 4294967296.0 * stats[1], need = stats[2] + 4294967296.0 * stats[3];
            WarpWaste = need > 0 ? busy / need : 1.0;
            Counts = ((int)stats[4], (int)stats[5]);
            AnyEscaped = Counts.InSet < (long)Width * Height;
            Done = true;
        }

        /// <summary>The bar the colours are held to against the CPU's (tests, --deephostprobe):
        /// all but <see cref="MaxFarShare"/> of a frame's pixels within this per channel. The
        /// CPU maps truncate where the shader rounds, and a pixel on the edge of a band
        /// (floor of a scaled smooth count) can fall on either side.</summary>
        public const int ColourTolerance = 2;
        public const double MaxFarShare = 0.001;

        public bool Matches(int pixels) => (long)Width * Height == pixels;

        /// <summary>Thread groups of the shader's 8×8 tiles.</summary>
        public uint GroupsX => (uint)((Width + 7) / 8);
        public uint GroupsY => (uint)((Height + 7) / 8);

        /// <summary>The shader's constants (DeepShadeKernelSource's cbuffer, 64 bytes).</summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct Constants
        {
            public uint Width, Height, MaxIter, InSetColor;
            public float DzMul0, DzMul1, DistMul0, DistMul1;
            public float DzMin, PxScale, DitherStrength;
            public uint IterShift;
            public uint Late, Pad0, Pad1, Pad2;
        }

        public const int ConstantBytes = 64;

        public Constants ToConstants()
        {
            var (z0, z1) = Halves(DzExp2);
            var (d0, d1) = Halves(-DzExp2);
            // A tile's 64 iteration counts are summed in 32 bits.
            int shift = 0;
            while (((long)Math.Max(MaxIter, 0) >> shift) * 64 > uint.MaxValue) shift++;
            return new Constants
            {
                Width = (uint)Width, Height = (uint)Height, MaxIter = (uint)Math.Max(MaxIter, 0), InSetColor = InSetColor,
                DzMul0 = z0, DzMul1 = z1, DistMul0 = d0, DistMul1 = d1,
                DzMin = (float)DzMin, PxScale = (float)PixelScale,
                IterShift = (uint)shift, Late = (uint)Math.Max(MaxIter, 0) / 2,   // IterationRescue.LateFrom
            };
        }

        // 2^e as two float factors: a deep frame's exponent is past a float's range, where
        // the product then saturates to 0 or infinity as the CPU's cast to float does.
        // Clamped, so a dz of exactly 0 stays 0.
        private static (float, float) Halves(int e)
        {
            e = Math.Clamp(e, -252, 252);
            int a = e / 2;
            return (MathF.ScaleB(1f, a), MathF.ScaleB(1f, e - a));
        }
    }
}
