// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// SeededHash.cs
//
// #2128 — the equation language's hash(x), hash(x, y) and rand(seed): a number in [0, 1) that depends on the
// arguments only. No state, so the live view, compiled equations (CPU and ILGPU) and --batch draw the same one.
//
// The mixing function is pcg4d of Mark Jarzynski and Marc Olano, "Hash Functions for GPU Rendering", Journal of
// Computer Graphics Techniques 9(3), 2020 (Docs/Resources-Bibliography.md, "jarzynski-olano-pcg4d"), whose design
// they credit to M. E. O'Neill's PCG. It is a reversible map of four 32-bit words and needs integer
// multiplication, addition, shift and xor only.
//
// What this file adds is how the arguments enter. The state starts at zero, and each argument is xored in and
// mixed: words x, y from its real part and z, w from its imaginary part (0 for a real number). A double's words
// are its low half and its high half, and the low word also takes the high one rotated by 12: a small whole
// number has only a few leading bits set, all in the high half, and a multiplication carries bits upwards only.
// -0 counts as 0, and a value that is not a number gives one that is not a number. The result is the last word
// over 2^32, which a double holds exactly.
//
// #2129 — Draw is the same hash in a numbered run with a random seed, for a pixel that is run many times. The run
// and the seed are mixed first, so each run has its own start state. Run 0 with seed 0 starts at zero: it is Of.

using System;

namespace FracturingFog.Models
{
    public static class SeededHash
    {
        private struct Words { public uint X, Y, Z, W; }

        /// <summary>hash(x) of x = <paramref name="re"/> + i <paramref name="im"/>.</summary>
        public static double Of(double re, double im)
        {
            if (double.IsNaN(re) || double.IsNaN(im)) return double.NaN;
            return Number(Absorb(default, re, im));
        }

        /// <summary>hash(x, y); rand(seed) is hash(n, seed).</summary>
        public static double Of(double re, double im, double re2, double im2)
        {
            if (double.IsNaN(re) || double.IsNaN(im) || double.IsNaN(re2) || double.IsNaN(im2)) return double.NaN;
            return Number(Absorb(Absorb(default, re, im), re2, im2));
        }

        /// <summary>#2129 — hash(x) in run <paramref name="run"/> with the user's random seed.</summary>
        public static double Draw(uint run, uint seed, double re, double im)
        {
            if (double.IsNaN(re) || double.IsNaN(im)) return double.NaN;
            return Number(Absorb(Start(run, seed), re, im));
        }

        /// <summary>#2129 — hash(x, y) in run <paramref name="run"/> with the user's random seed.</summary>
        public static double Draw(uint run, uint seed, double re, double im, double re2, double im2)
        {
            if (double.IsNaN(re) || double.IsNaN(im) || double.IsNaN(re2) || double.IsNaN(im2)) return double.NaN;
            return Number(Absorb(Absorb(Start(run, seed), re, im), re2, im2));
        }

        // Mixed on its own, not xored into the first argument's words: small run and step numbers together would
        // leave the lowest bits uneven.
        private static Words Start(uint run, uint seed)
        {
            Words v = default;
            if ((run | seed) == 0) return v;
            v.X = run;
            v.Y = seed;
            return Pcg4d(v);
        }

        private static double Number(Words v) => v.W * (1.0 / 4294967296.0);

        private static Words Absorb(Words v, double re, double im)
        {
            ulong a = Bits(re), b = Bits(im);
            uint ah = (uint)(a >> 32), bh = (uint)(b >> 32);
            v.X ^= (uint)a ^ ((ah << 12) | (ah >> 20));
            v.Y ^= ah;
            v.Z ^= (uint)b ^ ((bh << 12) | (bh >> 20));
            v.W ^= bh;
            return Pcg4d(v);
        }

        private static ulong Bits(double x)
        {
            ulong b = (ulong)BitConverter.DoubleToInt64Bits(x);
            return (b << 1) == 0 ? 0 : b;   // -0 is 0
        }

        // Jarzynski and Olano 2020, section 6.1.
        private static Words Pcg4d(Words v)
        {
            unchecked
            {
                v.X = v.X * 1664525u + 1013904223u;
                v.Y = v.Y * 1664525u + 1013904223u;
                v.Z = v.Z * 1664525u + 1013904223u;
                v.W = v.W * 1664525u + 1013904223u;
                v.X += v.Y * v.W; v.Y += v.Z * v.X; v.Z += v.X * v.Y; v.W += v.Y * v.Z;
                v.X ^= v.X >> 16; v.Y ^= v.Y >> 16; v.Z ^= v.Z >> 16; v.W ^= v.W >> 16;
                v.X += v.Y * v.W; v.Y += v.Z * v.X; v.Z += v.X * v.Y; v.W += v.Y * v.Z;
                return v;
            }
        }
    }
}
