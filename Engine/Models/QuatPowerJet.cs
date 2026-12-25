// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System.Runtime.CompilerServices;

namespace FracturingFog.Models
{
    /// <summary>#115 — q^n for a whole n ≥ 0 with its full derivative. Every power of q = w + v lies in
    /// the plane of 1 and v: q^n = A + B·v, where A and B are real polynomials in w and s = |v|². So the
    /// derivative in any direction, also one that does not commute with q, needs only the four partial
    /// derivatives of A and B, and no division (v = 0 is no special case). For n = 2 it is
    /// q·dq + dq·q.</summary>
    public readonly struct QuatPowerJet
    {
        private readonly double _a, _b, _aw, _as, _bw, _bs;

        private QuatPowerJet(double a, double b, double aw, double asq, double bw, double bs)
        { _a = a; _b = b; _aw = aw; _as = asq; _bw = bw; _bs = bs; }

        public static QuatPowerJet Of(Quat q, int n)
        {
            double w = q.W, s = q.X * q.X + q.Y * q.Y + q.Z * q.Z;
            double a = 1.0, b = 0.0, aw = 0.0, asq = 0.0, bw = 0.0, bs = 0.0;
            for (int k = 0; k < n; k++)
            {
                // (A + B·v)·(w + v) = (A·w − B·s) + (A + B·w)·v, and its partial derivatives.
                double naw = a + w * aw - s * bw, nas = w * asq - b - s * bs;
                double nbw = aw + b + w * bw, nbs = asq + w * bs;
                double na = w * a - s * b;
                b = a + w * b;
                a = na; aw = naw; asq = nas; bw = nbw; bs = nbs;
            }
            return new QuatPowerJet(a, b, aw, asq, bw, bs);
        }

        /// <summary>q^n.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Quat Value(Quat q) => new(_a, _b * q.X, _b * q.Y, _b * q.Z);

        /// <summary>The change of q^n for a small change <paramref name="dq"/> of q.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Quat Derivative(Quat q, Quat dq)
        {
            double ds = 2.0 * (q.X * dq.X + q.Y * dq.Y + q.Z * dq.Z);
            double db = _bw * dq.W + _bs * ds;
            return new Quat(_aw * dq.W + _as * ds, db * q.X + _b * dq.X, db * q.Y + _b * dq.Y, db * q.Z + _b * dq.Z);
        }
    }
}
