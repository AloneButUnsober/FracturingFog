// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;

namespace FracturingFog.Rendering
{
    /// <summary>#1664 — doubles as the float-exp numbers of the GPU kernels (#1331,
    /// MandelbrotKernelSource.FxHelpers): a float mantissa with max(|re|, |im|) in [1, 2)
    /// and one shared int exponent, value = m · 2^e; zero is (0, 0, <see cref="ZeroExp"/>).</summary>
    public static class GpuFloatExp
    {
        /// <summary>The kernels' FxZeroExp: the exponent of zero, below every other.</summary>
        public const int ZeroExp = -1000000;

        /// <summary>The complex (<paramref name="re"/>, <paramref name="im"/>) as float-exp.
        /// Finite inputs only.</summary>
        public static void Encode(double re, double im, out float mr, out float mi, out int e)
        {
            double a = Math.Max(Math.Abs(re), Math.Abs(im));
            if (a == 0) { mr = 0; mi = 0; e = ZeroExp; return; }
            e = Math.ILogB(a);
            mr = (float)Math.ScaleB(re, -e);
            mi = (float)Math.ScaleB(im, -e);
            // Rounding to float can carry the larger mantissa up to 2: renormalise.
            if (Math.Max(Math.Abs(mr), Math.Abs(mi)) >= 2f) { mr *= 0.5f; mi *= 0.5f; e++; }
        }

        /// <summary>A non-negative real as float-exp.</summary>
        public static void Encode(double v, out float m, out int e) => Encode(v, 0, out m, out _, out e);

        /// <summary>#1880 (epic #1428, C6a) — a host FloatExp complex (separate exponents)
        /// as the kernels' float-exp complex (one shared exponent): the same words as
        /// <see cref="Encode(double, double, out float, out float, out int)"/> gives its
        /// double value wherever double holds it. Past the int exponent's reach (FloatExp.Huge,
        /// the builders' x / 0) it is +∞ as that double would be.</summary>
        public static void Encode(FracturingFog.FFMath.CFx v, out float mr, out float mi, out int e)
        {
            bool zr = v.Re.IsZero, zi = v.Im.IsZero;
            if (zr && zi) { mr = 0; mi = 0; e = ZeroExp; return; }
            long eh = zr ? v.Im.E : zi ? v.Re.E : Math.Max(v.Re.E, v.Im.E);
            if (eh > MaxExp || eh < -MaxExp)
            {
                // Beyond any number the kernels meet: as the double ±∞ / 0 would encode.
                double inf = eh > 0 ? double.PositiveInfinity : 0;
                Encode(zr ? 0 : Math.CopySign(inf, v.Re.M), zi ? 0 : Math.CopySign(inf, v.Im.M), out mr, out mi, out e);
                return;
            }
            e = (int)eh;
            mr = zr ? 0f : (float)Math.ScaleB(v.Re.M, (int)Math.Max(v.Re.E - eh, -2000));
            mi = zi ? 0f : (float)Math.ScaleB(v.Im.M, (int)Math.Max(v.Im.E - eh, -2000));
            // Rounding to float can carry the larger mantissa up to 2: renormalise.
            if (Math.Max(Math.Abs(mr), Math.Abs(mi)) >= 2f) { mr *= 0.5f; mi *= 0.5f; e++; }
        }

        /// <summary>#1880 — a non-negative FloatExp real as float-exp.</summary>
        public static void Encode(FracturingFog.FFMath.FloatExp v, out float m, out int e)
            => Encode(new FracturingFog.FFMath.CFx(v, FracturingFog.FFMath.FloatExp.Zero), out m, out _, out e);

        // #1880 — the largest |exponent| a FloatExp is encoded with (far past any operand;
        // FloatExp.Huge is 2^60).
        private const long MaxExp = 1L << 28;

        // ── #1819 — two-float mantissas (foundation F-N, #2030) ───────────────────

        /// <summary>#1819 — 32-bit words per step of the float-exp LA kernel's step buffer
        /// (<see cref="PackStep"/>).</summary>
        public const int StepWords = 20;

        /// <summary>#1819 — the complex as a two-float mantissa and an exponent: four words,
        /// high re, im, low re, im (<see cref="GpuFloat2.Split"/>), the larger high part in
        /// [1, 2). About 48 bits, where <see cref="Encode(double, double, out float, out float, out int)"/>
        /// keeps 24. Finite inputs only.</summary>
        public static void Encode2(double re, double im, Span<uint> m, out int e)
        {
            double a = Math.Max(Math.Abs(re), Math.Abs(im));
            if (a == 0) { m[..4].Clear(); e = ZeroExp; return; }
            e = Math.ILogB(a);
            Split2(Math.ScaleB(re, -e), Math.ScaleB(im, -e), m, ref e);
        }

        /// <summary>#1819 — a host FloatExp complex the same way (<see cref="Encode(FracturingFog.FFMath.CFx, out float, out float, out int)"/>'s
        /// shared exponent).</summary>
        public static void Encode2(FracturingFog.FFMath.CFx v, Span<uint> m, out int e)
        {
            bool zr = v.Re.IsZero, zi = v.Im.IsZero;
            long eh = zr ? v.Im.E : zi ? v.Re.E : Math.Max(v.Re.E, v.Im.E);
            if ((zr && zi) || eh < -MaxExp) { m[..4].Clear(); e = ZeroExp; return; }
            e = (int)Math.Min(eh, MaxExp);
            Split2(zr ? 0 : Math.ScaleB(v.Re.M, (int)Math.Max(v.Re.E - eh, -2000)),
                   zi ? 0 : Math.ScaleB(v.Im.M, (int)Math.Max(v.Im.E - eh, -2000)), m, ref e);
        }

        // The mantissas (larger |part| in [1, 2)) as two floats each, halved where the
        // rounding to the high float carried up to 2.
        private static void Split2(double re, double im, Span<uint> m, ref int e)
        {
            if (Math.Max(Math.Abs((float)re), Math.Abs((float)im)) >= 2f) { re *= 0.5; im *= 0.5; e++; }
            var (rh, rl) = GpuFloat2.Split(re);
            var (ih, il) = GpuFloat2.Split(im);
            m[0] = BitConverter.SingleToUInt32Bits(rh); m[1] = BitConverter.SingleToUInt32Bits(ih);
            m[2] = BitConverter.SingleToUInt32Bits(rl); m[3] = BitConverter.SingleToUInt32Bits(il);
        }

        /// <summary>#1819 — one step of the LA stage table for the float-exp LA kernel, five
        /// uint4: the two-float mantissas of Ref, A and B; the exponents of Ref, A, B and Thr;
        /// Thr's mantissa, ThrC's mantissa and exponent, 0. <paramref name="dst"/> already holds
        /// the mantissas (its first 12 words).</summary>
        private static void PackTail(Span<uint> dst, int refE, int aE, int bE, float thrM, int thrE, float thrCM, int thrCE)
        {
            dst[12] = (uint)refE; dst[13] = (uint)aE; dst[14] = (uint)bE; dst[15] = (uint)thrE;
            dst[16] = BitConverter.SingleToUInt32Bits(thrM);
            dst[17] = BitConverter.SingleToUInt32Bits(thrCM); dst[18] = (uint)thrCE;
            dst[19] = 0;
        }

        /// <summary>#1819 — see <see cref="PackTail"/> for the layout.</summary>
        public static void PackStep(in FracturingFog.FFMath.LaStep s, Span<uint> dst)
        {
            Encode2(s.RefRe, s.RefIm, dst, out int re);
            Encode2(s.ARe, s.AIm, dst[4..], out int ae);
            Encode2(s.BRe, s.BIm, dst[8..], out int be);
            Encode(s.Thr, out float tm, out int te);
            Encode(s.ThrC, out float cm, out int ce);
            PackTail(dst, re, ae, be, tm, te, cm, ce);
        }

        /// <summary>#1880 / #1819 — a step of the float-exp table.</summary>
        public static void PackStep(in FracturingFog.FFMath.LaStepFx s, Span<uint> dst)
        {
            Encode2(s.RefRe, s.RefIm, dst, out int re);
            Encode2(s.A, dst[4..], out int ae);
            Encode2(s.B, dst[8..], out int be);
            Encode(s.Thr, out float tm, out int te);
            Encode(s.ThrC, out float cm, out int ce);
            PackTail(dst, re, ae, be, tm, te, cm, ce);
        }

        /// <summary>#1819 — the value of a two-float mantissa and exponent, in double.</summary>
        public static (double Re, double Im) Decode2(ReadOnlySpan<uint> m, int e)
        {
            if (e == ZeroExp) return (0, 0);
            static double F(uint u) => BitConverter.UInt32BitsToSingle(u);
            return (Math.ScaleB(F(m[0]) + F(m[2]), e), Math.ScaleB(F(m[1]) + F(m[3]), e));
        }

        /// <summary>The value of a float-exp complex, in double (tests, diagnostics).</summary>
        public static (double Re, double Im) Decode(float mr, float mi, int e)
            => e == ZeroExp ? (0, 0) : (Math.ScaleB(mr, e), Math.ScaleB(mi, e));
    }
}
