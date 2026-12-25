// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// OrbitRepeat.cs - #1979: the periodicity check every escape-time loop shares (Brent, BIT 20 (1980);
// the request is pauldelbrot's, fractalforums.org topic 5693; Docs/Resources-Bibliography.md).
//
// A pixel in an attracting cycle never meets the escape test, so it runs to the iteration cap. In
// floating point its orbit settles into an exact cycle long before that. The state is snapshotted at
// doubling step counts and compared BIT FOR BIT. The step is a function of the compared state (and of
// per-pixel constants), so a repeat proves the orbit cycles for good: the pixel is in set, whatever the
// cap. There is no tolerance, and so no false positive.
//
// What the caller owes:
//   - the state holds EVERYTHING the next step and the stop tests read: z; z and z_{n-1} for a formula
//     with memory; z and c where c moves (Spider). A step that reads the iteration number has no such
//     state and must not be checked;
//   - bits, not ==: +0 and -0 differ (atan2, log and sqrt tell them apart), and an orbit stuck on NaN
//     repeats;
//   - where the frame keeps anything of an in-set pixel's last state (Nova's final z), the loop runs on
//     to the cap's phase instead (NewtonCalculator does its own).
//
// One orbit takes far too long to repeat: with a real constant (Julia, Glynn), and for every c in Spider,
// the attractor is real and the imaginary part halves its way down to zero through a thousand bits, the
// last fifty of them denormal and slow. HitReal stops such an orbit too: the real parts repeat bit for bit
// while the imaginary ones, below 2^-200 at both ends, have at least halved in between. From there on
// nothing can change. The real parts do not see y (it enters them as y^2 < 2^-400, under any rounding), so
// they go on repeating; and y' = g y with the same real factors each time round, so what shrank it once
// shrinks it for good. This needs f(conj z) = conj f(z) near the real line with coefficients of ordinary
// size, which the built-in families have; a formula the user typed gets the bitwise test alone.
//
// The check runs every Stride-th step, which keeps it near 1 % of an escaping pixel's cost. A cycle of
// period p then shows after at most p further checks.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace FracturingFog;

/// <summary>Cycle check for a state of two doubles (z). Call <see cref="Hit"/> once per
/// <see cref="Stride"/> steps, after the step.</summary>
public struct OrbitRepeat
{
    /// <summary>The loops call the check when <c>(iter &amp; StrideMask) == StrideMask</c>.</summary>
    public const int Stride = 8, StrideMask = Stride - 1;

    // A signalling NaN: no arithmetic result has these bits, so the empty snapshot matches nothing.
    internal const long Never = 0x7FF0_0BAD_0BAD_0001;

    // HitReal: an imaginary part this small is invisible to the real part.
    internal const double Tiny = 1.0 / (1L << 50) / (1L << 50) / (1L << 50) / (1L << 50);   // 2^-200

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static bool Shrinks(double now, long snapshot)
    {
        double was = Math.Abs(BitConverter.Int64BitsToDouble(snapshot));
        return was < Tiny && Math.Abs(now) <= 0.5 * was;
    }

    private long _r, _i;
    private int _left, _span;

    public static OrbitRepeat Start() => new() { _r = Never, _i = Never, _left = 1, _span = 1 };

    /// <summary>True when (<paramref name="zr"/>, <paramref name="zi"/>) repeats the snapshot bit for bit.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Hit(double zr, double zi)
    {
        long a = BitConverter.DoubleToInt64Bits(zr), b = BitConverter.DoubleToInt64Bits(zi);
        if (((a ^ _r) | (b ^ _i)) == 0) return true;
        Next(a, b);
        return false;
    }

    /// <summary><see cref="Hit"/>, or the orbit settles on the real line (see the file header). For the
    /// built-in families only.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HitReal(double zr, double zi)
    {
        long a = BitConverter.DoubleToInt64Bits(zr), b = BitConverter.DoubleToInt64Bits(zi);
        if (a == _r && (b == _i || Shrinks(zi, _i))) return true;
        Next(a, b);
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Next(long a, long b)
    {
        if (--_left != 0) return;
        _r = a; _i = b;
        if (_span < 1 << 29) _span <<= 1;
        _left = _span;
    }
}

/// <summary><see cref="OrbitRepeat"/> for a state of four doubles: z and z_{n-1}, or z and a moving c.</summary>
public struct OrbitRepeat4
{
    private long _a, _b, _c, _d;
    private int _left, _span;

    public static OrbitRepeat4 Start() => new() { _a = OrbitRepeat.Never, _b = OrbitRepeat.Never, _left = 1, _span = 1 };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Hit(double zr, double zi, double wr, double wi)
    {
        long a = BitConverter.DoubleToInt64Bits(zr), b = BitConverter.DoubleToInt64Bits(zi);
        long c = BitConverter.DoubleToInt64Bits(wr), d = BitConverter.DoubleToInt64Bits(wi);
        if (((a ^ _a) | (b ^ _b) | (c ^ _c) | (d ^ _d)) == 0) return true;
        Next(a, b, c, d);
        return false;
    }

    /// <summary><see cref="OrbitRepeat.HitReal"/> for both halves of the state.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool HitReal(double zr, double zi, double wr, double wi)
    {
        long a = BitConverter.DoubleToInt64Bits(zr), b = BitConverter.DoubleToInt64Bits(zi);
        long c = BitConverter.DoubleToInt64Bits(wr), d = BitConverter.DoubleToInt64Bits(wi);
        if (((a ^ _a) | (c ^ _c)) == 0
            && (((b ^ _b) | (d ^ _d)) == 0 || OrbitRepeat.Shrinks(zi, _b) && OrbitRepeat.Shrinks(wi, _d))) return true;
        Next(a, b, c, d);
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Next(long a, long b, long c, long d)
    {
        if (--_left != 0) return;
        _a = a; _b = b; _c = c; _d = d;
        if (_span < 1 << 29) _span <<= 1;
        _left = _span;
    }
}

/// <summary><see cref="OrbitRepeat"/> for the four lanes of the generated calculators' AVX2 loop: z, or z
/// and z_{n-1} for a formula that reads <c>prev</c>.</summary>
public struct OrbitRepeat256
{
    private Vector256<long> _a, _b, _c, _d;
    private int _left, _span;

    public static OrbitRepeat256 Start()
        => new() { _a = Vector256.Create(OrbitRepeat.Never), _b = Vector256.Create(OrbitRepeat.Never), _left = 1, _span = 1 };

    /// <summary>All-ones in the lanes whose state repeats the snapshot (a frozen lane too: mask it out).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector256<long> Hits(Vector256<double> zr, Vector256<double> zi)
    {
        var a = zr.AsInt64(); var b = zi.AsInt64();
        var hit = Vector256.Equals(a, _a) & Vector256.Equals(b, _b);
        if (Due()) { _a = a; _b = b; }
        return hit;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector256<long> Hits(Vector256<double> zr, Vector256<double> zi, Vector256<double> wr, Vector256<double> wi)
    {
        var a = zr.AsInt64(); var b = zi.AsInt64(); var c = wr.AsInt64(); var d = wi.AsInt64();
        var hit = Vector256.Equals(a, _a) & Vector256.Equals(b, _b) & Vector256.Equals(c, _c) & Vector256.Equals(d, _d);
        if (Due()) { _a = a; _b = b; _c = c; _d = d; }
        return hit;
    }

    private bool Due()
    {
        if (--_left != 0) return false;
        if (_span < 1 << 29) _span <<= 1;
        _left = _span;
        return true;
    }
}

/// <summary><see cref="OrbitRepeat.HitReal"/> for the lanes of a <see cref="Vector{T}"/> loop.</summary>
public struct OrbitRepeatV
{
    private Vector<long> _r, _i;
    private int _left, _span;

    public static OrbitRepeatV Start()
        => new() { _r = new Vector<long>(OrbitRepeat.Never), _i = new Vector<long>(OrbitRepeat.Never), _left = 1, _span = 1 };

    /// <summary>All-ones in the lanes whose state repeats the snapshot. A frozen (escaped) lane repeats
    /// too: the caller masks it out.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector<long> Hits(Vector<double> zr, Vector<double> zi)
    {
        var a = Vector.AsVectorInt64(zr);
        var b = Vector.AsVectorInt64(zi);
        var was = Vector.Abs(Vector.AsVectorDouble(_i));
        var shrinks = Vector.LessThan(was, new Vector<double>(OrbitRepeat.Tiny))
                    & Vector.LessThanOrEqual(Vector.Abs(zi), was * new Vector<double>(0.5));
        var hit = Vector.Equals(a, _r) & (Vector.Equals(b, _i) | shrinks);
        if (--_left == 0)
        {
            _r = a; _i = b;
            if (_span < 1 << 29) _span <<= 1;
            _left = _span;
        }
        return hit;
    }
}
