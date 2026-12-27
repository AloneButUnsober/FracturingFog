// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1271 - how far a Mandelbrot reference orbit computed with rounding is from an exact one,
// stated as a shift of the centre, in pixels.
//
// The distance |Z~_n - Z_n| from the true orbit says little: a chaotic orbit leaves the true
// one after a few hundred steps in any precision, and the picture is still right. What a
// picture depends on is this. The computed orbit satisfies Z~_{n+1} = Z~_n^2 + c + e_n with a
// known, tiny e_n, and a pixel z~ = Z~ + d then satisfies z~' = z~^2 + (c + dc) + e_n: the
// pixel's own exact iteration with the same tiny kick. To first order the kicks up to step n act as
// one shift of c by
//     s_n = E_n / D_n,   E_{n+1} = 2 Z~_n E_n + e_n,   D_{n+1} = 2 Z~_n D_n + 1  (D = dZ/dc).
// Compared with the pixel spacing, s_n says how many pixels the picture is off.
// This is backward error analysis (Wilkinson); that the iteration shrinks earlier errors is in Munafo's
// Mu-Ency, and Coven, Kan and Yorke state an orbit's error as a change of the parameter for tent maps.
// Sources: Docs/Resources-Bibliography.md, "Accuracy of reference orbits".
//
// Kicks after a pixel has left the reference are not part of the common shift; they weigh 1 / D there,
// far less than the shift itself (report: Docs/Technical/OD-Orbit-Accuracy.md, section 4).
//
// Every e_n is measured exactly: a double is an integer times a power of two, so the limbs of
// Z~_n, their squares and the sum are exact in BigInteger. No orbit of higher precision is needed.
// Where the true orbit can still be followed, (Z~_n - Z_n) / D_n must give the same shift.

using System;
using System.Numerics;
using FracturingFog.FFMath;

namespace FracturingFog
{
    /// <summary>Fixed-point numbers with <see cref="Bits"/> fraction bits.</summary>
    internal sealed class FixedPoint(int bits)
    {
        public int Bits { get; } = bits;

        public BigInteger Of(double v)
        {
            if (v == 0) return BigInteger.Zero;
            long b = BitConverter.DoubleToInt64Bits(v);
            int e = (int)((b >> 52) & 0x7FF);
            var m = new BigInteger((b & 0xFFFFFFFFFFFFFL) | (e == 0 ? 0 : 1L << 52));
            int shift = Math.Max(e, 1) - 1075 + Bits;
            var r = shift >= 0 ? m << shift : m >> -shift;
            return v < 0 ? -r : r;
        }

        public BigInteger Of(OD a) => Of(a.X0) + Of(a.X1) + Of(a.X2) + Of(a.X3) + Of(a.X4) + Of(a.X5) + Of(a.X6) + Of(a.X7);

        public BigInteger Of(BigFloat a)
        {
            long shift = a.Exponent + Bits;
            return shift >= 0 ? a.Mantissa << (int)shift : a.Mantissa >> (int)-shift;
        }

        public FloatExp ToFx(BigInteger v)
        {
            if (v.IsZero) return FloatExp.Zero;
            int cut = (int)Math.Max(0, (long)BigInteger.Abs(v).GetBitLength() - 60);
            return FloatExp.FromDouble((double)(long)(v >> cut)).ScaleB(cut - Bits);
        }
    }

    /// <summary>A centre, exactly, with the limbs FF would carry for it.</summary>
    internal sealed record OrbitSite(string Name, OD X, OD Y);

    /// <summary>What one orbit's rounding amounts to.</summary>
    internal sealed class ShiftResult
    {
        /// <summary>Steps measured; the orbit stopped early if it escaped or came back to 0.</summary>
        public int Steps;
        public string End = "";
        /// <summary>log2 of the largest single rounding error, relative to |Z|^2 + |c|.</summary>
        public double WorstStepLog2 = double.NegativeInfinity;
        /// <summary>Largest |s_n| from the step where D has reached 1/pixel (or, if it never does, from its first step above 1000), and the largest at any step with |D| &gt; 1.</summary>
        public FloatExp Shift = FloatExp.Zero, ShiftAny = FloatExp.Zero;
        /// <summary>s_n where D reaches 1/pixel, or at the last step if it never does (as a vector).</summary>
        public CFx At = CFx.Zero;
        /// <summary>First step where the computed orbit is more than 1e-3 from the true one (0: never).</summary>
        public int LostAt;
        /// <summary>Largest relative difference between the two ways to get s_n, where both hold.</summary>
        public double WorstDisagreement;
        public int Compared;
        /// <summary>First step where |D| reaches 1/pixel (0: never), and log10 of the largest |D|.</summary>
        public int SeparatesAt;
        public double MaxDLog10;
    }

    internal static class OdOrbit
    {
        private static CFx Div(CFx a, CFx b)
        {
            var n = FloatExp.Norm2(b.Re, b.Im);
            return new CFx((a.Re * b.Re + a.Im * b.Im) / n, (a.Im * b.Re - a.Re * b.Im) / n);
        }

        /// <summary>Measures the orbit z(n), n = 0..length, of the centre (cx, cy) in
        /// <paramref name="fp"/>'s fixed point. <paramref name="pixelLog10"/> is the pixel spacing.</summary>
        public static ShiftResult Measure(FixedPoint fp, BigInteger cx, BigInteger cy, int length,
            Func<int, (BigInteger Re, BigInteger Im)> z, double pixelLog10, bool followTrueOrbit = true)
        {
            var r = new ShiftResult();
            int bits = fp.Bits;
            var pixel = FloatExp.FromLog10(pixelLog10);
            var one = FloatExp.One;
            double cAbs = Math.Sqrt(Sq(fp.ToFx(cx).ToDouble()) + Sq(fp.ToFx(cy).ToDouble()));
            CFx d = CFx.Zero, e = CFx.Zero;
            BigInteger tr = 0, ti = 0;
            bool follow = followTrueOrbit;
            double maxD = double.NegativeInfinity;
            var (zr, zi) = z(0);
            bool above = false;
            for (int n = 0; n < length; n++)
            {
                var zf = new CFx(fp.ToFx(zr), fp.ToFx(zi));
                // The exact step from the computed Z~_n, and how far the computed Z~_{n+1} is from it.
                BigInteger re = ((zr * zr - zi * zi) >> bits) + cx, im = ((zr * zi) >> (bits - 1)) + cy;
                var (nr, ni) = z(n + 1);
                var err = new CFx(fp.ToFx(nr - re), fp.ToFx(ni - im));
                double z2 = FloatExp.Norm2(zf.Re, zf.Im).ToDouble();
                if (!err.IsZero) r.WorstStepLog2 = Math.Max(r.WorstStepLog2, err.Log2Abs() - Math.Log2(z2 + cAbs));
                e = (zf * e).Twice() + err;
                d = (zf * d).Twice().PlusOne();
                (zr, zi) = (nr, ni);
                r.Steps = n + 1;

                double dl = d.Log2Abs();
                maxD = Math.Max(maxD, dl);
                if (dl > 0)
                {
                    var s = Div(e, d);
                    var size = s.Magnitude();
                    r.ShiftAny = FloatExp.Max(r.ShiftAny, size);
                    if (r.SeparatesAt == 0 && !FloatExp.AbsLess(d.Magnitude() * pixel, one)) { r.SeparatesAt = n + 1; r.Shift = FloatExp.Zero; }
                    above |= dl > 10;
                    if (above) r.Shift = FloatExp.Max(r.Shift, size);
                    if (r.SeparatesAt == 0 || r.SeparatesAt == n + 1) r.At = s;
                }

                if (follow)
                {
                    BigInteger t = ((tr * tr - ti * ti) >> bits) + cx;
                    ti = ((tr * ti) >> (bits - 1)) + cy;
                    tr = t;
                    var gap = new CFx(fp.ToFx(zr - tr), fp.ToFx(zi - ti));
                    double g = gap.Log2Abs();
                    if (g > -10) { r.LostAt = n + 1; follow = false; }
                    // Both ways hold while the gap is small enough for its square to be lost, and large
                    // enough to stand clear of the true orbit's own rounding.
                    else if (dl > 10 && g < -45 && !gap.IsZero)
                    {
                        var other = Div(gap, d);
                        double diff = Math.Pow(2, (other - Div(e, d)).Log2Abs() - other.Log2Abs());
                        r.WorstDisagreement = Math.Max(r.WorstDisagreement, diff);
                        r.Compared++;
                    }
                }
            }
            r.MaxDLog10 = maxD * 0.30102999566398120;
            return r;
        }

        private static double Sq(double v) => v * v;

        /// <summary>The exact orbit in fixed point, as the eight limbs FF stores, up to the escape
        /// or <paramref name="maxIter"/>. With <paramref name="roundTo"/> &gt; 0 every step is rounded to that many
        /// fraction bits: a reference with too few digits, on purpose.</summary>
        public static MandelbrotCalculator.OrbitOD Orbit(FixedPoint fp, OrbitSite c, BigInteger cx, BigInteger cy, int maxIter, int roundTo = 0)
        {
            int bits = fp.Bits;
            var a = new double[16][];
            for (int i = 0; i < 16; i++) a[i] = new double[maxIter + 1];
            BigInteger zr = 0, zi = 0;
            int n = 0;
            for (; ; n++)
            {
                double hr = Store(fp, zr, a, 0, n), hi = Store(fp, zi, a, 8, n);
                if (n == maxIter || hr * hr + hi * hi >= 512.0 * 512.0) break;
                BigInteger t = ((zr * zr - zi * zi) >> bits) + cx;
                zi = ((zr * zi) >> (bits - 1)) + cy;
                zr = t;
                if (roundTo > 0) { zr = RoundTo(zr, bits - roundTo); zi = RoundTo(zi, bits - roundTo); }
            }
            return new MandelbrotCalculator.OrbitOD
            {
                CentreX = c.X.X0, CentreXLo = c.X.X1, CentreX2 = c.X.X2, CentreX3 = c.X.X3,
                CentreX4 = c.X.X4, CentreX5 = c.X.X5, CentreX6 = c.X.X6, CentreX7 = c.X.X7,
                CentreY = c.Y.X0, CentreYLo = c.Y.X1, CentreY2 = c.Y.X2, CentreY3 = c.Y.X3,
                CentreY4 = c.Y.X4, CentreY5 = c.Y.X5, CentreY6 = c.Y.X6, CentreY7 = c.Y.X7,
                MaxIter = maxIter, RefLen = n, Escaped = n < maxIter,
                Zr = a[0], ZrLo = a[1], ZrX2 = a[2], ZrX3 = a[3], ZrX4 = a[4], ZrX5 = a[5], ZrX6 = a[6], ZrX7 = a[7],
                Zi = a[8], ZiLo = a[9], ZiX2 = a[10], ZiX3 = a[11], ZiX4 = a[12], ZiX5 = a[13], ZiX6 = a[14], ZiX7 = a[15],
            };
        }

        private static BigInteger RoundTo(BigInteger v, int drop) => ((v + (BigInteger.One << (drop - 1))) >> drop) << drop;

        // Greedy split into eight doubles, each the nearest to what is left.
        private static double Store(FixedPoint fp, BigInteger v, double[][] a, int at, int n)
        {
            for (int i = 0; i < 8 && !v.IsZero; i++)
            {
                double d = Nearest(fp, v);
                a[at + i][n] = d;
                v -= fp.Of(d);
            }
            return a[at][n];
        }

        private static double Nearest(FixedPoint fp, BigInteger v)
        {
            var m = BigInteger.Abs(v);
            int cut = (int)Math.Max(0, (long)m.GetBitLength() - 60);
            var top = m >> cut << 1;
            if (cut > 0 && !(m & ((BigInteger.One << cut) - 1)).IsZero) top |= 1;   // sticky: the cast rounds right
            return Math.ScaleB((double)(ulong)top, cut - 1 - fp.Bits) * v.Sign;
        }

        /// <summary>Exact iteration count of one point, as the renderer counts (|Z| &gt;= 512).</summary>
        public static int Count(FixedPoint fp, BigInteger cx, BigInteger cy, int maxIter)
        {
            int bits = fp.Bits;
            BigInteger zr = 0, zi = 0, esc = new BigInteger(512 * 512) << bits;
            for (int n = 0; n < maxIter; n++)
            {
                BigInteger a = (zr * zr) >> bits, b = (zi * zi) >> bits;
                if (a + b >= esc) return n;
                zi = ((zr * zi) >> (bits - 1)) + cy;
                zr = a - b + cx;
            }
            return maxIter;
        }

        public static OD ToOD(FixedPoint fp, BigInteger v)
        {
            var l = new double[8];
            for (int i = 0; i < 8 && !v.IsZero; i++) { l[i] = Nearest(fp, v); v -= fp.Of(l[i]); }
            return new OD(l[0], l[1], l[2], l[3], l[4], l[5], l[6], l[7]);
        }
    }
}
