// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Runtime.InteropServices;

namespace FracturingFog.Rendering
{
    /// <summary>#1664 — the cbuffer of the float-exp LA kernel (LaKernelSource.BuildFloatExp,
    /// <c>PerturbLaFxParams</c>), byte for byte: 40 32-bit scalars, 160 bytes. Shared by the
    /// D3D11 and Vulkan backends. #1819: the pixel scale and offsets, RefC, C and 1/Z have a
    /// low word each (the fields ending in L): two floats, high + low.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct GpuLaFxParams
    {
        public float ScaleM; public int ScaleE; public float OffX0, OffY0;
        public int Width, Height, MaxIter, RefLen, RowBase, Stages, AtLen, MaxLen, Wave, BandRows, Band;
        public float EscapeR2;
        public float AtThrCM; public int AtThrCE; public float AtEsc2;
        public float AtRefCR, AtRefCI;
        public float AtCR, AtCI; public int AtCE;
        public float AtInvZR, AtInvZI; public int AtInvZE;
        public float ScaleML, OffX0L, OffY0L;
        public float AtRefCRL, AtRefCIL, AtCRL, AtCIL, AtInvZRL, AtInvZIL;
        public int Periodicity, Pad0, Pad1, Pad2;   // #1809: a GpuPeriodicity mode

        public const int Bytes = 160;

        /// <summary>#1887 — the float-exp LA kernel runs this AT: it has one, and its escape
        /// radius² fits the float the kernel compares |z'|² against.</summary>
        public static bool AtUsable(in GpuLaAt at) => at.Len > 0 && at.Esc2 <= float.MaxValue;

        /// <summary>#1882 — the largest |binary exponent| of the pixel scale the kernel is
        /// given (zoom ~1e150,000): its float-exp exponents stay far from int overflow and
        /// from its zero exponent (<see cref="GpuFloatExp.ZeroExp"/>).</summary>
        public const int MaxScaleExponent = 500_000;

        /// <summary>The frame's parameters (RowBase / Wave / BandRows / Band are set per band,
        /// MaxLen from the steps, <see cref="GpuLaInts.MaxLen"/>, and Periodicity by the kernel).
        /// #1882 (epic #1428, C6b) — the pixel scale is <paramref name="scale"/> ·
        /// 2^<paramref name="scaleExp2"/>: past double's range (zoom past ~1e300) the host
        /// passes a FloatExp's mantissa and exponent.</summary>
        public static GpuLaFxParams Make(int width, int height, double scale, int maxIter, double escapeRadius2,
            double offsetX0, double offsetY0, int refLen, int stages, GpuLaAt at, int scaleExp2 = 0)
        {
            if (!(scale > 0) || !double.IsFinite(scale)) throw new ArgumentOutOfRangeException(nameof(scale));
            long el = (long)Math.ILogB(scale) + scaleExp2;
            if (el > MaxScaleExponent || el < -MaxScaleExponent) throw new ArgumentOutOfRangeException(nameof(scaleExp2));
            int e = (int)el;
            var p = new GpuLaFxParams
            {
                ScaleE = e,
                Width = width, Height = height, MaxIter = maxIter, RefLen = refLen,
                // #1887 — no AT where its escape radius² is past float's range (it runs to
                // 2^256): leaving the AT at FLT_MAX instead (#1886's clamp) put up to 1.3 % of a
                // minibrot frame's pixels off by up to 95 % (S1887); the stages alone are right.
                Stages = stages, AtLen = AtUsable(at) ? at.Len : 0,
                EscapeR2 = (float)escapeRadius2,
                // #1886 — the kernel compares |z'|² in float: an Esc² past FLT_MAX (it runs to
                // 2^256) became +∞, so the AT never escaped and a pixel that leaves it ran to
                // the cap (in set). #1887: such an AT is not passed at all (AtLen 0, above).
                AtEsc2 = (float)Math.Min(at.Esc2, float.MaxValue),
            };
            (p.ScaleM, p.ScaleML) = GpuFloat2.Split(Math.ScaleB(scale, -Math.ILogB(scale)));
            (p.OffX0, p.OffX0L) = GpuFloat2.Split(offsetX0);
            (p.OffY0, p.OffY0L) = GpuFloat2.Split(offsetY0);
            (p.AtRefCR, p.AtRefCRL) = GpuFloat2.Split(at.RefCRe);
            (p.AtRefCI, p.AtRefCIL) = GpuFloat2.Split(at.RefCIm);
            Span<uint> c = stackalloc uint[4], iz = stackalloc uint[4];
            if (p.AtLen > 0 && at.CFx is { } cfx && at.InvZFx is { } izfx && at.ThrCFx is { } tfx)
            {
                // #1886 — the float-exp AT (past double).
                GpuFloatExp.Encode(tfx, out p.AtThrCM, out p.AtThrCE);
                GpuFloatExp.Encode2(cfx, c, out p.AtCE);
                GpuFloatExp.Encode2(izfx, iz, out p.AtInvZE);
            }
            else if (p.AtLen > 0)
            {
                GpuFloatExp.Encode(at.ThrC, out p.AtThrCM, out p.AtThrCE);
                GpuFloatExp.Encode2(at.CRe, at.CIm, c, out p.AtCE);
                GpuFloatExp.Encode2(at.InvZRe, at.InvZIm, iz, out p.AtInvZE);
            }
            else
            {
                p.AtThrCE = p.AtCE = p.AtInvZE = GpuFloatExp.ZeroExp;
            }
            static float F(uint u) => BitConverter.UInt32BitsToSingle(u);
            p.AtCR = F(c[0]); p.AtCI = F(c[1]); p.AtCRL = F(c[2]); p.AtCIL = F(c[3]);
            p.AtInvZR = F(iz[0]); p.AtInvZI = F(iz[1]); p.AtInvZRL = F(iz[2]); p.AtInvZIL = F(iz[3]);
            return p;
        }
    }
}
