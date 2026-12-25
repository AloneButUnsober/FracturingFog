// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1940 (epic #1253) — the pixel loop for λ·sin z, λ·cos z and λ·exp z (EntirePlan, whose header has the
// step). Everything around it is Render's: the reference, the BLA table (a conformal one, B = 0), secondary
// references for glitched pixels, direct iteration for what is left.
//
// δ = d·2^s, dz/dz₀ = v·2^t. While |δ| ≥ 2^−300 s is 0 and δ a plain double. Below, d is kept near 1: the
// frame may start there (zoom past ~1e90), and a passage of a critical point squares δ. So this loop needs
// no prelude, and it can go back to the scaled form at any step.
//
// Alone: once |δ| ≥ ~1e-3 the pixel goes on in plain double. Its offset is then far above z's rounding,
// ~1e-13 of it, so what is left of the orbit is a view no deeper than ~1e3 drawn by a double loop; and the
// maps add z to numbers of size 1, so nothing later needs δ to more digits than that. (It would be wrong for
// z² + c near a nucleus, where δ and z are both tiny.) Without it the reference form loses digits that no
// test on f′ sees: for e^z, δ′ = f(Z)·(e^δ − 1) is −f(Z) plus a remainder as soon as Re δ is a few units
// below 0, and f(Z) may be 1e20.
//
// The reference's precision: a frame that spans d at a critical point leaves it spanning d², so its pixels may
// come closer together on the way than they are in the view, and the reference has to resolve them there too.
// (In a parameter plane ε is added on every step and keeps them apart; here nothing does.)
// EntireOrbitBits measures it.
//
// A caller that colours by the crossing of the axis takes the pixel through ExitSink, with z one step before
// (modulo 2π along the periodic axis).

using System;
using System.Runtime.CompilerServices;
using FracturingFog.FFMath;

namespace FracturingFog.Perturbation;

public static partial class PerturbationEngine
{
    /// <summary>#1940 — <see cref="PixelSink"/> with z one iteration before as well (the point the last step
    /// started from; meaningless at iteration 0 and for a pixel that did not escape). Both points are modulo 2π along the map's periodic axis.
    /// Right after a BLA skip the earlier one is the reference's (EntirePlan only).</summary>
    public delegate void ExitSink(int idx, int iter, double zr, double zi, double prevR, double prevI, double dvr, double dvi);

    private const double EntireScaleBelow2 = 2.4e-181;   // |δ|² < ~2^−600: δ goes to d·2^s
    private const int EntireDoubleFrom = -200;           // |δ| ≥ 2^this: back to a plain double

    private static void Emit(PixelSink sink, in Frame f, int idx, int iter, double zr, double zi, double prevR, double prevI, double dvr, double dvi)
    {
        if (f.Exit is { } x) x(idx, iter, zr, zi, prevR, prevI, dvr, dvi);
        else sink(idx, iter, zr, zi, dvr, dvi);
    }

    // δ = d·2^s to its form for the next step.
    private static void RescaleDelta(ref double dr, ref double di, ref int s)
    {
        int l = LogB(dr, di);
        if (l == int.MaxValue) return;   // ∞ / NaN: the escape test takes it
        long e = l == int.MinValue ? long.MinValue : (long)s + l;
        if (e < -(1 << 28)) { dr = di = 0; s = 0; }   // 0, or as good
        else if (e >= EntireDoubleFrom) { dr = Math.ScaleB(dr, s); di = Math.ScaleB(di, s); s = 0; }
        else if (l is > 60 or < -60) { dr = Math.ScaleB(dr, -l); di = Math.ScaleB(di, -l); s += l; }
    }

    // v·2^t ← g·2^ge·v·2^t, v kept inside double's range on both sides (e^z shrinks a derivative too).
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void DerivTimes(double gr, double gi, int ge, ref double vr, ref double vi, ref int t)
    {
        double r = gr * vr - gi * vi; vi = gr * vi + gi * vr; vr = r;
        t += ge;
        double m = Math.Max(Math.Abs(vr), Math.Abs(vi));
        if (m is < 1e200 and > 1e-200 || m == 0 || !double.IsFinite(m)) return;
        int k = Math.ILogB(m);
        if (t + (long)k < -(1 << 28)) { vr = vi = 0; t = 0; return; }
        vr = Math.ScaleB(vr, -k); vi = Math.ScaleB(vi, -k); t += k;
    }

    // The bits the reference orbit needs: the δ of a pixel one pixel off the centre is followed along it, and
    // its smallest size counts, once δ has grown back to where pixels separate. (An orbit drawn to an
    // attracting cycle shrinks δ for good, and no picture depends on it.) Without the bits to spare.
    private static int EntireOrbitBits(EntirePlan plan, Reference r, in Frame f, double scale)
    {
        double dr = scale, di = 0.3 * scale;
        int s = f.S0, low = 0;
        for (int n = 0; n + 1 < r.Len; n++)
        {
            RescaleDelta(ref dr, ref di, ref s);
            if (dr == 0 && di == 0) return 0;
            if (s == 0 && dr * dr + di * di >= plan.AloneFrom2) return -low;
            low = Math.Min(low, s + LogB(dr, di));
            plan.Step(r.Steps![n], dr, di, s, out dr, out di, out s, out _, out _, out _);
        }
        return r.HasEsc ? -low : 0;
    }

    // One pixel against a reference: PixelAny's contract (−1 finished, else the iteration it glitched at).
    // AggressiveOptimization, here and on Alone: compiled once, fully. The runtime's instrumented first version of
    // a loop that every thread runs at once was 5 times slower, and later frames did not all recover from it.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int PixelEntire(EntirePlan plan, Reference r, in Frame f, double ox, double oy, int maxIter, int idx,
                                   PixelSink sink, ref Counters c)
    {
        double dr = ox - r.OffX, di = oy - r.OffY, vr = 1, vi = 0;
        int s = f.S0, t = 0;
        double zr = 0, zi = 0, pzr = 0, pzi = 0;
        var bla = r.Bla;
        var steps = r.Steps!;
        int n = 0;   // the iteration, and the reference's index: no rebase on the dynamic plane
        for (; n < maxIter; n++)
        {
            double d2 = dr * dr + di * di;
            if (s != 0 || d2 < EntireScaleBelow2) { RescaleDelta(ref dr, ref di, ref s); d2 = dr * dr + di * di; }
            if (bla != null)
            {
                int bi = bla.Lookup(n, s == 0 ? d2 : Math.ScaleB(d2, 2 * s), Math.Min(r.Len - 1, maxIter));
                if (bi >= 0 && bla.Data[bi].L >= 2)
                {
                    ref readonly var e = ref bla.Data[bi];
                    double ndr = e.ARe * dr - e.AIm * di;
                    di = e.ARe * di + e.AIm * dr; dr = ndr;
                    DerivTimes(e.ARe, e.AIm, 0, ref vr, ref vi, ref t);
                    n += e.L - 1;
                    c.Skips++;
                    if (s != 0) c.Scaled++;
                    zr = r.Zr[n]; zi = r.Zi[n];   // inside a skip the pixel is the reference, to the tolerance
                    continue;
                }
            }

            pzr = zr; pzi = zi;
            zr = r.Zr[n] + (s == 0 ? dr : Math.ScaleB(dr, s)); zi = r.Zi[n] + (s == 0 ? di : Math.ScaleB(di, s));
            if (plan.Exits(zr, zi)) break;
            if (s == 0 && d2 >= plan.AloneFrom2)
                return Alone(plan, zr, zi, pzr, pzi, vr, vi, t, n, maxIter, idx, sink, f, ref c);

            if (plan.Step(steps[n], dr, di, s, out double nr, out double ni, out int ns, out double gr, out double gi, out int ge))
                return n;
            DerivTimes(gr, gi, ge, ref vr, ref vi, ref t);
            if (n + 1 >= r.Len)
            {
                // The reference escapes on this step. The pixel escapes with it, or is far enough from it by
                // now to go on alone; else another reference takes it.
                double tr = Math.ScaleB(nr, ns), ti = Math.ScaleB(ni, ns), er = r.EscR + tr, ei = r.EscI + ti;
                if (plan.Exits(er, ei))
                {
                    var (ovr, ovi) = Deliver(vr, vi, t, f);
                    Emit(sink, f, idx, n + 1, er, ei, zr, zi, ovr, ovi);
                    return -1;
                }
                return tr * tr + ti * ti >= plan.AloneFrom2
                    ? Alone(plan, er, ei, zr, zi, vr, vi, t, n + 1, maxIter, idx, sink, f, ref c) : n;
            }
            dr = nr; di = ni; s = ns;
            if (s != 0) c.Scaled++;
        }
        var (dvr, dvi) = Deliver(vr, vi, t, f);
        Emit(sink, f, idx, n, zr, zi, pzr, pzi, dvr, dvi);
        return -1;
    }

    // Finish a pixel in plain double from (z, dz/dz₀) at iteration <paramref name="iter"/>, whose escape test
    // is done. z alone decides its own future here, so a z that comes back exactly is in set (Brent's cycle
    // search, the saved point moving at every power of two).
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int Alone(EntirePlan plan, double zr, double zi, double pzr, double pzi, double vr, double vi, int t,
                             int iter, int maxIter, int idx, PixelSink sink, in Frame f, ref Counters c)
    {
        c.Alone++;
        double sr = double.NaN, si = 0;
        for (int k = 0, next = 16; iter < maxIter; k++)
        {
            plan.Eval(zr, zi, out double fr, out double fi, out double gr, out double gi);
            DerivTimes(gr, gi, 0, ref vr, ref vi, ref t);
            pzr = zr; pzi = zi;
            zr = fr; zi = fi;
            iter++;
            if (plan.Exits(zr, zi)) break;
            if (zr == sr && zi == si) { iter = maxIter; break; }
            if (k == next) { sr = zr; si = zi; next *= 2; }
        }
        var (dvr, dvi) = Deliver(vr, vi, t, f);
        Emit(sink, f, idx, iter, zr, zi, pzr, pzi, dvr, dvi);
        return -1;
    }
}
