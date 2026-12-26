// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// GpuMath.cs
//
// Elementary functions for ILGPU kernels whose arguments have no bound: an
// equation the user typed (generated calculators, the User Bulb).
//
// On NVIDIA cards ILGPU.Algorithms 1.5.3 supplies the double versions
// (https://github.com/m4rs-mt/ILGPU). Its Sin, Cos and Tan bring the angle into
// range with "while (x > pi) x -= 2 pi". From about 1e16 on that subtraction
// changes nothing, and infinity never gets smaller, so the kernel never ends:
// the launch cannot be cancelled and the program waits for it for ever. Exp, and
// with it Sinh, Cosh, Tanh and Pow, doubles its result once per factor 2 of the
// answer, up to 2^31 times for a huge argument. The functions here bound the
// argument first. Inside the bounds they are the plain Math call, bit for bit.

using System;
using System.Text.RegularExpressions;

namespace FracturingFog.Calculators.Gpu;

/// <summary>Kernel-callable Math functions that end for every argument (see the file comment).</summary>
public static class GpuMath
{
    /// <summary>Angles up to this size go to the library as they are (at most 160 turns to take off).</summary>
    public const double MaxPlainAngle = 1000.0;

    private const double TwoPi = 2.0 * Math.PI;
    private const double ExpMax = 709.782712893384;    // above: exp is infinite in double
    private const double ExpMin = -745.1332191019412;  // below: exp is 0 in double
    private const double HypMax = 711.0;               // above: sinh and cosh are infinite in double

    /// <summary>The angle, less whole turns when it is large. Not a number for an infinite one, as sin
    /// and cos of infinity are. Past about 1e15 a double no longer resolves a turn: the result is then
    /// some angle in range, not the exact remainder.</summary>
    public static double Angle(double x)
    {
        double a = Math.Abs(x);
        if (a <= MaxPlainAngle) return x;
        if (!(a <= double.MaxValue)) return double.NaN;
        // A step leaves an error of about 1e-16 of the size, so 1e308 takes some twenty steps.
        for (int i = 0; i < 32 && Math.Abs(x) > 4.0; i++)
            x -= TwoPi * Math.Floor(x / TwoPi + 0.5);
        return Math.Abs(x) <= 4.0 ? x : 0.0;
    }

    public static double Sin(double x) => Math.Sin(Angle(x));
    public static double Cos(double x) => Math.Cos(Angle(x));
    public static double Tan(double x) => Math.Tan(Angle(x));

    public static double Exp(double x)
    {
        if (x > ExpMax) return double.PositiveInfinity;
        if (x < ExpMin) return 0.0;
        return Math.Exp(x);
    }

    public static double Sinh(double x)
    {
        if (x > HypMax) return double.PositiveInfinity;
        if (x < -HypMax) return double.NegativeInfinity;
        return Math.Sinh(x);
    }

    public static double Cosh(double x)
    {
        if (Math.Abs(x) > HypMax) return double.PositiveInfinity;
        return Math.Cosh(x);
    }

    public static double Tanh(double x)
    {
        if (x > 20.0) return 1.0;     // 1 to the last bit from 19.1 on
        if (x < -20.0) return -1.0;
        return Math.Tanh(x);
    }

    /// <summary>x to the y. Exponents up to 1000 are the plain call; a larger one is settled by the size
    /// of the result where that is out of double's range.</summary>
    public static double Pow(double x, double y)
    {
        if (Math.Abs(y) <= 1000.0) return Math.Pow(x, y);
        double a = Math.Abs(x);
        if (a > 0.0 && a <= double.MaxValue)
        {
            if (x < 0.0 && Math.Floor(y) != y) return double.NaN;
            double e = y * Math.Log(a);
            bool odd = x < 0.0 && Math.Floor(y * 0.5) != y * 0.5;
            if (e > ExpMax) return odd ? double.NegativeInfinity : double.PositiveInfinity;
            if (e < ExpMin) return 0.0;
        }
        return Math.Pow(x, y);
    }

    private static readonly Regex s_calls = new(@"(?<![\w.])Math\.(?=(?:Sin|Cos|Tan|Exp|Sinh|Cosh|Tanh|Pow)\()", RegexOptions.CultureInvariant);

    /// <summary>C# source for a kernel, its calls of the functions above sent here.</summary>
    public static string Route(string source) => s_calls.Replace(source, "FracturingFog.Calculators.Gpu.GpuMath.");
}
