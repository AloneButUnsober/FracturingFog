// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2358 — the double-double, quad-double and octuple-double operations against exact
// arithmetic. QD.Square() returned three limbs of accuracy, not four (worst 2^-160 instead
// of 2^-211), so a reference orbit between zoom 1e25 and 1e50 was that of a centre up to
// 2 pixels away at 3e47; every route agreed with the others, since they share the
// reference. The judges here share nothing with the arithmetic under test:
//   • each operation's result against the exact one: a double is an integer times a power of
//     two, so sums, products and squares of limbs are exact in BigInteger, on operands with
//     full limbs, with short ones (zero low limbs) and with cancelling sums. The error
//     bounds are per operation, relative to the operands' magnitude;
//   • the 3e47 view (FF's 3E47 Test region) against exact iteration of sampled pixels.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Threading.Tasks;
using FracturingFog.Calculators.Gpu;
using FracturingFog.FFMath;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes UseGpuPerturbation
public sealed class S2358ExtendedArithmeticTests(ITestOutputHelper output) : IDisposable
{
    private readonly bool _gp = MandelbrotCalculator.UseGpuPerturbation;
    public void Dispose() => MandelbrotCalculator.UseGpuPerturbation = _gp;

    private const int Bits = 1400;   // the fixed point: products of 8 limbs reach 2^-860

    private static BigInteger Fix(double v, int bits = Bits)
    {
        if (v == 0) return BigInteger.Zero;
        long b = BitConverter.DoubleToInt64Bits(v);
        int e = (int)((b >> 52) & 0x7FF);
        var m = new BigInteger((b & 0xFFFFFFFFFFFFFL) | (e == 0 ? 0 : 1L << 52));
        int shift = Math.Max(e, 1) - 1075 + bits;
        Assert.True(shift >= 0 || bits != Bits, "precondition: the fixed point holds every operand exactly");
        BigInteger r = shift >= 0 ? m << shift : m >> -shift;
        return v < 0 ? -r : r;
    }

    private static BigInteger Sum(params double[] limbs) => limbs.Aggregate(BigInteger.Zero, (a, l) => a + Fix(l));
    private static BigInteger E(DD a) => Sum(a.Hi, a.Lo);
    private static BigInteger E(QD a) => Sum(a.X0, a.X1, a.X2, a.X3);
    private static BigInteger E(OD a) => Sum(a.X0, a.X1, a.X2, a.X3, a.X4, a.X5, a.X6, a.X7);

    // The limbs of a random number: each the double nearest to what is left.
    private static double[] Limbs(Random rng, int limbs, int keep) => Split(Number(rng) >> rng.Next(0, 6), limbs, keep);

    // |x| < 1/2 with 600 random bits, in the fixed point.
    private static BigInteger Number(Random rng)
    {
        var bytes = new byte[76];
        rng.NextBytes(bytes);
        bytes[^1] = 0;
        var x = new BigInteger(bytes) << (Bits - 601);
        return rng.Next(2) == 0 ? x : -x;
    }

    private static double[] Split(BigInteger x, int limbs, int keep)
    {
        var l = new double[limbs];
        for (int i = 0; i < keep && !x.IsZero; i++)
        {
            // To the nearest double: 64 bits and a sticky one, then the cast's rounding.
            int cut = (int)Math.Max(0, (long)BigInteger.Abs(x).GetBitLength() - 60);
            var top = BigInteger.Abs(x) >> cut << 1;
            if (cut > 0 && !(BigInteger.Abs(x) & ((BigInteger.One << cut) - 1)).IsZero) top |= 1;
            l[i] = Math.ScaleB((double)(ulong)top, cut - 1 - Bits) * x.Sign;
            x -= Fix(l[i]);
        }
        return l;
    }

    // log2 of |got − want| / |scale|, −∞ for exact.
    private static double Err(BigInteger got, BigInteger want, BigInteger scale)
    {
        var d = BigInteger.Abs(got - want);
        return d.IsZero ? double.NegativeInfinity : BigInteger.Log(d, 2) - BigInteger.Log(BigInteger.Abs(scale), 2);
    }

    private static BigInteger Mul(BigInteger a, BigInteger b) => (a * b) >> Bits;
    private static BigInteger Div(BigInteger a, BigInteger b) => (a << Bits) / b;

    [Theory]
    [InlineData("DD", 2, -103)]
    [InlineData("DD4", 2, -103)]
    [InlineData("QD", 4, -208)]
    [InlineData("GpuQD", 4, -208)]
    [InlineData("OD", 8, -418)]
    public void Each_Operation_Has_The_Accuracy_Of_Its_Limbs(string type, int limbs, int bound)
    {
        if (type == "DD4" && !(Avx2.IsSupported && Fma.IsSupported)) Assert.Skip("no AVX2 / FMA on this machine");
        var rng = new Random(2358);
        var worst = new Dictionary<string, double>();
        void Note(string op, BigInteger got, BigInteger want, BigInteger scale)
            => worst[op] = Math.Max(worst.GetValueOrDefault(op, double.NegativeInfinity), Err(got, want, scale));
        for (int i = 0; i < 4000; i++)
        {
            // Full limbs, mostly; sometimes a shorter operand (zero low limbs).
            double[] a = Limbs(rng, limbs, i % 4 == 0 ? rng.Next(1, limbs + 1) : limbs), b = Limbs(rng, limbs, i % 4 == 1 ? rng.Next(1, limbs + 1) : limbs);
            if (i % 5 == 2) b = Split(-Sum(a) + (Number(rng) >> rng.Next(10, 250)), limbs, limbs);   // a cancelling sum (the bound stays relative to |a| + |b|)
            BigInteger A = Sum(a), B = Sum(b), mag = BigInteger.Abs(A) + BigInteger.Abs(B);
            double d = b[0];
            if (type == "DD")
            {
                var x = new DD(a[0], a[1]); var y = new DD(b[0], b[1]);
                Note("a + b", E(x + y), A + B, mag); Note("a - b", E(x - y), A - B, mag); Note("a * b", E(x * y), Mul(A, B), Mul(A, B));
                Note("Square", E(x.Square()), Mul(A, A), Mul(A, A)); Note("a + double", E(x + d), A + Fix(d), mag); Note("a * double", E(x * d), Mul(A, Fix(d)), Mul(A, Fix(d))); Note("a / b", E(x / y), Div(A, B), Div(A, B));
            }
            else if (type == "DD4")
            {
                // The four-lane double-double (AVX2 + FMA): the operands in lane 2.
                static DD4 Lane(double[] l) => new(Vector256.Create(1.0, 2.0, l[0], 3.0), Vector256.Create(0.0, 0.0, l[1], 0.0));
                static BigInteger E4(DD4 v) => Sum(v.Hi.GetElement(2), v.Lo.GetElement(2));
                DD4 x = Lane(a), y = Lane(b);
                Note("a + b", E4(x + y), A + B, mag); Note("a - b", E4(x - y), A - B, mag); Note("a * b", E4(x * y), Mul(A, B), Mul(A, B));
                Note("Square", E4(x.Square()), Mul(A, A), Mul(A, A)); Note("a + double", E4(x + d), A + Fix(d), mag); Note("a * double", E4(x * d), Mul(A, Fix(d)), Mul(A, Fix(d)));
            }
            else if (type == "GpuQD")
            {
                // The quad-double of the GPU reference orbit (UseGpuReferenceOrbit), on the host.
                static BigInteger EG(GpuQD v) => Sum(v.X0, v.X1, v.X2, v.X3);
                var x = new GpuQD(a[0], a[1], a[2], a[3]); var y = new GpuQD(b[0], b[1], b[2], b[3]);
                Note("a + b", EG(GpuQDMath.Add(x, y)), A + B, mag); Note("a - b", EG(GpuQDMath.Sub(x, y)), A - B, mag); Note("a * b", EG(GpuQDMath.Mul(x, y)), Mul(A, B), Mul(A, B));
                Note("Square", EG(GpuQDMath.Square(x)), Mul(A, A), Mul(A, A)); Note("a + double", EG(GpuQDMath.AddD(x, d)), A + Fix(d), mag); Note("a * double", EG(GpuQDMath.MulD(x, d)), Mul(A, Fix(d)), Mul(A, Fix(d)));
            }
            else if (type == "QD")
            {
                var x = new QD(a[0], a[1], a[2], a[3]); var y = new QD(b[0], b[1], b[2], b[3]);
                Note("a + b", E(x + y), A + B, mag); Note("a - b", E(x - y), A - B, mag); Note("a * b", E(x * y), Mul(A, B), Mul(A, B));
                Note("Square", E(x.Square()), Mul(A, A), Mul(A, A)); Note("a + double", E(x + d), A + Fix(d), mag); Note("a * double", E(x * d), Mul(A, Fix(d)), Mul(A, Fix(d))); Note("a / b", E(x / y), Div(A, B), Div(A, B));
            }
            else
            {
                var x = new OD(a[0], a[1], a[2], a[3], a[4], a[5], a[6], a[7]); var y = new OD(b[0], b[1], b[2], b[3], b[4], b[5], b[6], b[7]);
                Note("a + b", E(x + y), A + B, mag); Note("a - b", E(x - y), A - B, mag); Note("a * b", E(x * y), Mul(A, B), Mul(A, B));
                Note("Square", E(x.Square()), Mul(A, A), Mul(A, A)); Note("a + double", E(x + d), A + Fix(d), mag); Note("a * double", E(x * d), Mul(A, Fix(d)), Mul(A, Fix(d))); Note("a / b", E(x / y), Div(A, B), Div(A, B));
                Note("Twice", E(x.Twice()), 2 * A, A);
            }
        }
        output.WriteLine($"{type}: worst error " + string.Join(", ", worst.Select(w => $"{w.Key} 2^{w.Value:F1}")));
        Assert.All(worst, w => Assert.True(w.Value <= bound, $"{type} {w.Key}: worst error 2^{w.Value:F1}, bound 2^{bound}"));
    }

    [Fact]
    public void The_3e47_View_Matches_Exact_Iteration()
    {
        MandelbrotCalculator.UseGpuPerturbation = false;
        const int w = 240, h = 135, samples = 48, bits = 400;
        var s = S1664Scenes.E47;
        var c = S1664Scenes.Calc(s, null, w, h);
        Assert.StartsWith("QD-PT", c.LastPrecisionLabel);
        double scale = 3.5 / Math.Max(w, h) / S1664Scenes.FfZoom(s, w, h);
        BigInteger Centre(double[] l) => l.Aggregate(BigInteger.Zero, (a, v) => a + Fix(v, bits));
        BigInteger cr = Centre(s.X), ci = Centre(s.Y), esc = new BigInteger(512 * 512) << bits;
        var rng = new Random(2358);
        var idx = Enumerable.Range(0, w * h).OrderBy(_ => rng.Next()).Take(samples).ToArray();
        var ex = new int[samples];
        Parallel.For(0, samples, q =>
        {
            BigInteger pr = cr + Fix((idx[q] % w - w * 0.5) * scale, bits), pi = ci + Fix((idx[q] / w - h * 0.5) * scale, bits), zr = 0, zi = 0;
            int n = 0;
            for (; n < s.Iter; n++)
            {
                BigInteger zr2 = (zr * zr) >> bits, zi2 = (zi * zi) >> bits;
                if (zr2 + zi2 >= esc) break;
                zi = ((zr * zi) >> (bits - 1)) + pi;
                zr = zr2 - zi2 + pr;
            }
            ex[q] = n;
        });
        int ok = Enumerable.Range(0, samples).Count(q => c.IterationBuffer[idx[q]] == ex[q]);
        output.WriteLine($"3e47: {ok} of {samples} pixels have the exact iteration count ({ex.Min()}..{ex.Max()})");
        Assert.True(ex.Distinct().Count() > samples / 3, "precondition: the samples differ");
        Assert.True(ok >= samples - 1, $"{ok} of {samples}");   // (before #2358: about half)
    }
}
