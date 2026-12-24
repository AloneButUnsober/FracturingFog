// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// GpuFloat2Check.cs — #2030: do the two-float helpers (Rendering.D3D/Float2KernelSource.cs)
// compute what they should on this device? They rest on every float operation being rounded
// on its own and in order, which a shader compiler or driver may undo (a fused
// multiply-add, a reordered sum), so the check runs the shipped HLSL on the GPU:
//   • TwoSum2 and TwoProd2 must be exact: the two results add up to the sum / product, and
//     the first is the nearest float. (A sum of two floats this close in size and a product
//     of two floats are exact in double, so double is the judge.)
//   • CMulAdd2 (a · b + c) and CAdd2 are held against exact integers: the error stays under a
//     few units of 2^-48 of the terms' sizes.
// Run by S2030Float2KernelTests (Vulkan) and --fp32parityprobe arith (D3D11, WARP).

using System;
using System.Collections.Generic;
using System.Numerics;
using FracturingFog.Rendering;

namespace FracturingFog.Calculators.Gpu
{
    /// <summary>#2030 — the two-float helpers checked on a device (see the file header).</summary>
    public static class GpuFloat2Check
    {
        /// <summary>Cases per run; the check frame is this wide and four rows high.</summary>
        public const int Cases = 1024;

        /// <summary>The check entry's rows: TwoSum2, TwoProd2, CMulAdd2, CAdd2.</summary>
        public const int Rows = 4;

        /// <summary>The allowed error of CMulAdd2 and CAdd2, in 2^-48 of the sum of the terms' sizes.</summary>
        public const double MaxUnits = 8;

        /// <summary>The operands, three complex numbers per case (a, b, c), as the reference-orbit
        /// arrays the kernel splits into two floats each.</summary>
        public static (double[] Re, double[] Im) Operands(int seed = 2030)
        {
            var rng = new Random(seed);
            double Value(int spread)
            {
                double m = 1 + rng.NextDouble();
                if (rng.Next(4) == 0) m = 2 - Math.ScaleB(rng.Next(1, 1 << 12), -30);   // mantissas near all ones
                return (rng.Next(2) == 0 ? m : -m) * Math.ScaleB(1, rng.Next(-spread, spread + 1));
            }
            var re = new double[3 * Cases]; var im = new double[3 * Cases];
            for (int i = 0; i < Cases; i++)
            {
                for (int k = 0; k < 3; k++) { re[3 * i + k] = Value(10); im[3 * i + k] = Value(10); }
                switch (i % 8)
                {
                    case 1: re[3 * i + 1] = -re[3 * i] * (1 + 1e-6); break;             // the sum cancels
                    case 2:                                                             // c cancels a . b
                        var p = new Complex(re[3 * i], im[3 * i]) * new Complex(re[3 * i + 1], im[3 * i + 1]);
                        (re[3 * i + 2], im[3 * i + 2]) = (-p.Real * (1 + 1e-9), -p.Imaginary);
                        break;
                    case 3: re[3 * i + 2] = 0; im[3 * i + 1] = 0; break;
                }
            }
            return (re, im);
        }

        /// <summary>Runs the check entry through <paramref name="run"/> (the kernel's
        /// RunPerturbFloat2 with its check hook set) and judges it: one line per helper, and the
        /// number of helpers that failed.</summary>
        public static (List<string> Lines, int Failures) Run(IGpuKernel k)
        {
            var (re, im) = Operands();
            int n = Cases * Rows;
            var it = new int[n]; var sm = new float[n];
            var x0 = new float[n]; var y0 = new float[n]; var x1 = new float[n]; var y1 = new float[n];
            k.RunPerturbFloat2(Cases, Rows, 1.0, 1, 4.0, 0, 0, re, im, 3 * Cases, it, sm, x0, y0, x1, y1);

            int badSum = 0, badProd = 0, badMad = 0, badAdd = 0, plainSum = 0, plainProd = 0;
            double worstMad = 0, worstAdd = 0;
            for (int i = 0; i < Cases; i++)
                for (int c = 0; c < 2; c++)
                {
                    float Part(double[] r, double[] m, int j) => GpuFloat2.Split(c == 0 ? r[j] : m[j]).Hi;
                    float a = Part(re, im, 3 * i), b = Part(re, im, 3 * i + 1);
                    float H(int row) => c == 0 ? x0[row * Cases + i] : y0[row * Cases + i];
                    float L(int row) => c == 0 ? x1[row * Cases + i] : y1[row * Cases + i];
                    double sum = (double)a + b, prod = (double)a * b;
                    if (H(0) != (float)sum || (double)H(0) + L(0) != sum) badSum++;
                    if (H(1) != (float)prod || (double)H(1) + L(1) != prod) badProd++;
                    if ((float)sum != sum) plainSum++;
                    if ((float)prod != prod) plainProd++;

                    // Exact integers, in units of 2^-200, from the two-float operands.
                    BigInteger X(int j, bool imag) { var (h, l) = GpuFloat2.Split(imag ? im[j] : re[j]); return Fixed(h) + Fixed(l); }
                    BigInteger ar = X(3 * i, false), ai = X(3 * i, true), br = X(3 * i + 1, false), bi = X(3 * i + 1, true),
                               cc = X(3 * i + 2, c == 1);
                    BigInteger t1 = c == 0 ? ar * br : ar * bi, t2 = c == 0 ? -ai * bi : ai * br;
                    BigInteger truth = t1 + t2 + (cc << Frac), got = (Fixed(H(2)) + Fixed(L(2))) << Frac;
                    BigInteger size = BigInteger.Abs(t1) + BigInteger.Abs(t2) + (BigInteger.Abs(cc) << Frac);
                    double u = Units(got - truth, size);
                    worstMad = Math.Max(worstMad, u);
                    if (!(u <= MaxUnits)) badMad++;
                    BigInteger s1 = c == 0 ? ar : ai, s2 = c == 0 ? br : bi;
                    u = Units(Fixed(H(3)) + Fixed(L(3)) - s1 - s2, BigInteger.Abs(s1) + BigInteger.Abs(s2));
                    worstAdd = Math.Max(worstAdd, u);
                    if (!(u <= MaxUnits)) badAdd++;
                }
            int all = Cases * 2;
            var lines = new List<string>
            {
                $"two-sum: {badSum} of {all} not exact ({plainSum} need the error word)",
                $"two-product: {badProd} of {all} not exact ({plainProd} need the error word)",
                $"a . b + c: {badMad} of {all} past {MaxUnits} units of 2^-48, worst {worstMad:F2}",
                $"a + b: {badAdd} of {all} past {MaxUnits} units of 2^-48, worst {worstAdd:F2}",
            };
            int failures = (badSum > 0 ? 1 : 0) + (badProd > 0 ? 1 : 0) + (badMad > 0 ? 1 : 0) + (badAdd > 0 ? 1 : 0);
            // The operands must exercise the error words, or an all-float shader would pass.
            if (plainSum < all / 2 || plainProd < all / 2) { lines.Add("the operands do not exercise the error words"); failures++; }
            return (lines, failures);
        }

        private const int Frac = 200;

        // v · 2^200 (exact: every operand is a multiple of 2^-80 or so).
        private static BigInteger Fixed(double v)
        {
            if (!double.IsFinite(v)) return BigInteger.One << 2000;   // fails every bound
            if (v == 0) return BigInteger.Zero;
            int e = Math.ILogB(v) - 52;
            var m = new BigInteger(Math.ScaleB(v, -e));
            return e + Frac >= 0 ? m << (e + Frac) : m >> -(e + Frac);
        }

        private static double Units(BigInteger error, BigInteger size)
            => size.IsZero ? (error.IsZero ? 0 : double.PositiveInfinity) : (double)((BigInteger.Abs(error) << 48) * 1000 / size) / 1000;
    }
}
