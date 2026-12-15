// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// SoftDoubleCheck.cs (#2163, Physics DSL P4 — epic #2159)
//
// The independent check of the software double library (Rendering.D3D/SoftDoubleSource.cs, FDLIBM
// ports) on a real GPU: an OdeFamily whose FamInit evaluates one library function per item (the
// function's index in y[0], its arguments in y[1], y[2]) into channel 0 and stops after one step,
// so the ODE template's own buffers carry the values back. The reference is .NET's Math, which the
// CPU route of every family calls; distance is counted in units in the last place (ulps). The
// random samples per function and the bounds the library is held to live here, so
// S2163SoftDoubleTests (Vulkan) and --odegpuprobe functions (D3D11 hardware, WARP, Vulkan) measure
// the same thing.

using System;
using System.Collections.Generic;
using System.Threading;

namespace FracturingFog.Calculators.Gpu;

public static class SoftDoubleCheck
{
    /// <summary>The functions checked, in the family's index order.</summary>
    public enum Fn { Sin, Cos, Tan, Exp, Log, Pow, Atan, Atan2, Asin, Acos, Sqrt, Div, Floor, Ceil, Trunc }

    /// <summary>2^19·π/2: past it sin / cos / tan reduce through the multi-word path (k_rem_pio2.c).</summary>
    public const double TrigMediumRange = 823549.6;

    /// <summary>The family's one parameter: the zero rate FamDeriv reads (see the HLSL).</summary>
    public static readonly double[] ZeroRate = { 0.0 };

    /// <summary>The stated bound per function, in ulps against .NET Math, over the sample of
    /// <see cref="Inputs"/> (whose ranges <see cref="RangeText"/> names).</summary>
    /// Atan2 is 2: FDLIBM's e_atan2.c takes atan of the rounded quotient |y / x|, whose half-ulp
    /// error atan carries on (by up to ~0.64 of an ulp near |y| = |x|), on top of atan's own.
    public static long Bound(Fn f) => f switch
    {
        Fn.Floor or Fn.Ceil or Fn.Trunc => 0,
        Fn.Tan or Fn.Asin or Fn.Acos => 4,
        Fn.Atan2 => 2,
        _ => 1,
    };

    /// <summary>The special arguments checked for every function (crossed for the two-argument ones):
    /// signed zeros, infinities, NaN, ±1, the smallest subnormal, the largest double, a negative and
    /// a subnormal-range normal.</summary>
    public static readonly double[] Specials =
    {
        0.0, -0.0, double.PositiveInfinity, double.NegativeInfinity, double.NaN, 1.0, -1.0,
        double.Epsilon, -double.Epsilon, double.MaxValue, -double.MaxValue, 0.5, 2.0, -3.0, 2.2250738585072014E-308,
    };

    /// <summary>Every function at <see cref="Specials"/> on the GPU against .NET Math: a finite nonzero
    /// result may differ by the function's bound, zeros, infinities and NaN must match exactly (sign
    /// included; any NaN matches NaN). Returns the mismatches, or null when the kernel fails.</summary>
    public static List<string>? SpecialMismatches(IOdeTraceKernel kernel)
    {
        var cases = new List<(Fn F, double A, double B)>();
        foreach (Fn f in Enum.GetValues<Fn>())
            foreach (double a in Specials)
                foreach (double b in f is Fn.Pow or Fn.Atan2 or Fn.Div ? Specials : new[] { 0.0 })
                    cases.Add((f, a, b));
        var fns = new Fn[cases.Count];
        var aa = new double[cases.Count];
        var bb = new double[cases.Count];
        for (int i = 0; i < cases.Count; i++) (fns[i], aa[i], bb[i]) = cases[i];
        var g = Gpu(kernel, fns, aa, bb);
        if (g == null) return null;
        var bad = new List<string>();
        for (int i = 0; i < cases.Count; i++)
        {
            var (f, a, b) = cases[i];
            double cpu = Cpu(f, a, b);
            bool ok = double.IsFinite(cpu) && cpu != 0
                ? Ulps(g[i], cpu) <= Bound(f)
                : BitConverter.DoubleToInt64Bits(g[i]) == BitConverter.DoubleToInt64Bits(cpu) || (double.IsNaN(cpu) && double.IsNaN(g[i]));
            if (!ok) bad.Add($"{f}({a:R}, {b:R}): gpu {g[i]:R} cpu {cpu:R}");
        }
        return bad;
    }

    /// <summary>The sample's ranges, for reports.</summary>
    public static string RangeText(Fn f) => f switch
    {
        Fn.Sin or Fn.Cos or Fn.Tan => "all finite x: |x| up to 2^1023, incl. near multiples of pi/2",
        Fn.Exp => "x in [-745, 709.78], incl. |x| < 1e-6",
        Fn.Log => "x in [2^-1074, 2^1024), incl. subnormals and 1 +- 1e-3",
        Fn.Pow => "x in [2^-30, 2^30], y in [-30, 30]; x < 0 with integer y; y = 0.5; |x| in [2^-1022, 2^1024), y in [-4, 4] (overflow, underflow)",
        Fn.Atan => "|x| in [2^-40, 2^70]",
        Fn.Atan2 => "|y|, |x| in [2^-30, 2^30], all signs",
        Fn.Asin or Fn.Acos => "x in [-1, 1], incl. 1 - 2^-50",
        Fn.Sqrt => "x in [2^-1074, 2^1024)",
        Fn.Div => "|a|, |b| in [2^-500, 2^500]",
        _ => "|x| in [2^-5, 2^60]",
    };

    public static readonly OdeFamily Family = new("SoftDoubleCheck", 3, 1, """
// The rate is FP(0) = 0 from the parameter buffer, not a literal: FXC aborts ("internal error:
// compilation aborted unexpectedly") constant-folding an RK45 step whose rates are all literal zeros.
void FamDeriv(REAL y[DIM], out REAL dy[DIM]) { dy[0] = FP(0); dy[1] = FP(0); dy[2] = FP(0); }
REAL FamMaxStep(REAL y[DIM]) { return RL(1.0); }
void FamInit(REAL y[DIM], inout REAL ch[NCH])
{
    int id = (int)(float)y[0];
    REAL a = y[1], b = y[2], v;
    if (id == 0) v = R_sin(a);
    else if (id == 1) v = R_cos(a);
    else if (id == 2) v = R_tan(a);
    else if (id == 3) v = R_exp(a);
    else if (id == 4) v = R_log(a);
    else if (id == 5) v = R_pow(a, b);
    else if (id == 6) v = R_atan(a);
    else if (id == 7) v = R_atan2(a, b);
    else if (id == 8) v = R_asin(a);
    else if (id == 9) v = R_acos(a);
    else if (id == 10) v = R_sqrt(a);
    else if (id == 11) v = R_div(a, b);
    else if (id == 12) v = R_floor(a);
    else if (id == 13) v = R_ceil(a);
    else v = R_trunc(a);
    ch[0] = v;
}
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { body = -1; return 3; }
""");

    /// <summary>.NET's value of <paramref name="f"/>.</summary>
    public static double Cpu(Fn f, double a, double b) => f switch
    {
        Fn.Sin => Math.Sin(a),
        Fn.Cos => Math.Cos(a),
        Fn.Tan => Math.Tan(a),
        Fn.Exp => Math.Exp(a),
        Fn.Log => Math.Log(a),
        Fn.Pow => Math.Pow(a, b),
        Fn.Atan => Math.Atan(a),
        Fn.Atan2 => Math.Atan2(a, b),
        Fn.Asin => Math.Asin(a),
        Fn.Acos => Math.Acos(a),
        Fn.Sqrt => Math.Sqrt(a),
        Fn.Div => a / b,
        Fn.Floor => Math.Floor(a),
        Fn.Ceil => Math.Ceiling(a),
        _ => Math.Truncate(a),
    };

    /// <summary>Evaluate on the GPU in double: item i is function <paramref name="fns"/>[i] at
    /// (<paramref name="a"/>[i], <paramref name="b"/>[i]). Null when the kernel fails (LastError).</summary>
    public static double[]? Gpu(IOdeTraceKernel kernel, IReadOnlyList<Fn> fns, double[] a, double[] b, CancellationToken ct = default)
    {
        int n = fns.Count;
        var r = kernel.Trace(new OdeJob
        {
            Family = Family, FamilyParams = ZeroRate, Count = n, Single = false, MaxSteps = 1, InitialStep = 1e-6,
            Launches = (first, count, dst) =>
            {
                for (int i = 0; i < count; i++)
                {
                    dst[i * 3] = (int)fns[first + i];
                    dst[i * 3 + 1] = a[first + i];
                    dst[i * 3 + 2] = b[first + i];
                }
            },
        }, ct);
        if (r == null) return null;
        var v = new double[n];
        Array.Copy(r.Channels, v, n);
        return v;
    }

    /// <summary>Units in the last place between <paramref name="x"/> and <paramref name="y"/>: 0 when
    /// equal (±0 alike) or both NaN, long.MaxValue when only one is NaN.</summary>
    public static long Ulps(double x, double y)
    {
        if (double.IsNaN(x) || double.IsNaN(y)) return double.IsNaN(x) && double.IsNaN(y) ? 0 : long.MaxValue;
        if (x == y) return 0;
        static long Ord(double d)
        {
            long bits = BitConverter.DoubleToInt64Bits(d);
            return bits < 0 ? unchecked(long.MinValue - bits) : bits;
        }
        long ox = Ord(x), oy = Ord(y);
        ulong d = ox > oy ? unchecked((ulong)(ox - oy)) : unchecked((ulong)(oy - ox));
        return d > long.MaxValue ? long.MaxValue : (long)d;
    }

    /// <summary>A random sample of <paramref name="count"/> arguments for <paramref name="f"/> (seeded).</summary>
    public static (double[] A, double[] B) Inputs(Fn f, int count, int seed)
    {
        var rng = new Random(seed * 31 + (int)f);
        var a = new double[count];
        var b = new double[count];
        double U(double lo, double hi) => lo + (hi - lo) * rng.NextDouble();
        double Sign() => rng.Next(2) == 0 ? -1.0 : 1.0;
        double LogU(double e0, double e1) => Math.Pow(2.0, U(e0, e1));
        for (int i = 0; i < count; i++)
        {
            int pick = rng.Next(10);
            switch (f)
            {
                case Fn.Sin or Fn.Cos or Fn.Tan:
                    a[i] = pick switch
                    {
                        < 3 => U(-10, 10),
                        < 5 => U(-1000, 1000),
                        < 7 => U(-TrigMediumRange, TrigMediumRange),
                        < 9 => Sign() * LogU(19, 1023.99),   // the multi-word reduction
                        // near a multiple of π/2 (the reduction's cancellation cases)
                        _ => Sign() * (rng.Next(1, 500000) * (Math.PI / 2) + U(-1e-6, 1e-6)),
                    };
                    break;
                case Fn.Exp:
                    a[i] = pick switch { < 5 => U(-745, 709.78), < 8 => U(-5, 5), _ => U(-1e-6, 1e-6) };
                    break;
                case Fn.Log:
                    a[i] = pick switch
                    {
                        < 6 => LogU(-1022, 1023.99),
                        < 7 => BitConverter.Int64BitsToDouble(rng.NextInt64(1, 1L << 52)),   // subnormal
                        _ => 1.0 + U(-1e-3, 1e-3),
                    };
                    break;
                case Fn.Pow:
                    if (pick < 6) { a[i] = LogU(-30, 30); b[i] = U(-30, 30); }
                    else if (pick < 8) { a[i] = -LogU(-10, 10); b[i] = rng.Next(-20, 21); }
                    else if (pick < 9) { a[i] = LogU(-30, 30); b[i] = 0.5; }
                    else { a[i] = Sign() * LogU(-1022, 1023.99); b[i] = rng.Next(2) == 0 ? U(-4, 4) : rng.Next(-4, 5); }   // past the double range too
                    break;
                case Fn.Atan:
                    a[i] = Sign() * LogU(-40, 70);
                    break;
                case Fn.Atan2:
                    a[i] = Sign() * LogU(-30, 30);
                    b[i] = Sign() * LogU(-30, 30);
                    break;
                case Fn.Asin or Fn.Acos:
                    a[i] = pick < 8 ? U(-1, 1) : Sign() * (1.0 - LogU(-50, -1));
                    break;
                case Fn.Sqrt:
                    a[i] = pick < 9 ? LogU(-1022, 1023.99) : BitConverter.Int64BitsToDouble(rng.NextInt64(1, 1L << 52));
                    break;
                case Fn.Div:
                    a[i] = Sign() * LogU(-500, 500);
                    b[i] = Sign() * LogU(-500, 500);
                    break;
                default:
                    a[i] = Sign() * LogU(-5, 60);
                    break;
            }
        }
        return (a, b);
    }

    /// <summary>One function's result on a kernel.</summary>
    public sealed record Report(Fn Function, int Count, long MaxUlps, double MaxAt, int OverBound);

    /// <summary>Measure every function on <paramref name="kernel"/> with <paramref name="perFunction"/>
    /// random arguments each. Null when the kernel fails.</summary>
    public static List<Report>? Measure(IOdeTraceKernel kernel, int perFunction, int seed, CancellationToken ct = default)
    {
        var fns = new List<Fn>();
        var aa = new List<double>();
        var bb = new List<double>();
        foreach (Fn f in Enum.GetValues<Fn>())
        {
            var (a, b) = Inputs(f, perFunction, seed);
            for (int i = 0; i < perFunction; i++) { fns.Add(f); aa.Add(a[i]); bb.Add(b[i]); }
        }
        var av = aa.ToArray();
        var bv = bb.ToArray();
        var g = Gpu(kernel, fns, av, bv, ct);
        if (g == null) return null;
        var reports = new List<Report>();
        foreach (Fn f in Enum.GetValues<Fn>())
        {
            long max = 0; double at = double.NaN; int over = 0;
            for (int i = 0; i < fns.Count; i++)
            {
                if (fns[i] != f) continue;
                long u = Ulps(g[i], Cpu(f, av[i], bv[i]));
                if (u > Bound(f)) over++;
                if (u > max || double.IsNaN(at)) { if (u >= max) { max = u; at = av[i]; } }
            }
            reports.Add(new Report(f, perFunction, max, at, over));
        }
        return reports;
    }
}
