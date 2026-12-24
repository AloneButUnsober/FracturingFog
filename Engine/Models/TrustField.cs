// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// TrustField.cs (#2272, foundation F-C)
//
// One flag byte per pixel saying why its outcome is in doubt, and, where the family conserves something,
// how far that quantity moved. The trajectory families fill it as they store each launch, on the CPU and
// from the GPU's results alike; FrameTrust (the status bar's badges) counts it, the trust overlay
// (#2265, TrustMask) marks its pixels, and the run report (#2235) is meant to read the same bytes.
//
// The reason of an undecided launch is worked out from what every trace returns: its accepted steps, its
// time and its final state. A launch still undecided at the time limit is just undecided.

using System;

using FracturingFog.Render;

namespace FracturingFog.Models;

/// <summary>#2272 — a calculator that keeps a <see cref="TrustField"/>.</summary>
public interface ITrustSource
{
    /// <summary>The field of the last frame (a preview's own while one is shown), or null.</summary>
    TrustField? Trust { get; }
}

/// <summary>#2272 — an escape-time calculator whose iteration counts are on the CPU after every frame
/// (<see cref="IterationCap"/> = never escaped).</summary>
public interface IIterationCountSource
{
    int[]? IterationCounts { get; }
    int IterationCap { get; }
    int Pixels { get; }
}

/// <summary>#2272 — the per-pixel trust flags of one frame.</summary>
public sealed class TrustField
{
    /// <summary>Per pixel; <see cref="TrustFlag.NotALaunch"/> where nothing was launched.</summary>
    public TrustFlag[] Flags { get; private set; } = Array.Empty<TrustFlag>();
    /// <summary>Per pixel: relative drift of <see cref="DriftOf"/>, NaN where it was not measured, negative where the pixel
    /// was filled from its block's ring (the ring pixel's, <see cref="Fill"/>). Empty for a
    /// family that conserves nothing.</summary>
    public float[] Drift { get; private set; } = Array.Empty<float>();
    /// <summary>The conserved quantity, or null.</summary>
    public string? DriftOf { get; private set; }

    /// <summary>The integrator's relative tolerance; NaN for a fixed-step method (#2235).</summary>
    public double Tolerance => _tolerance;

    /// <summary>#2235 — the step budget and the time limit the frame ran with (NaN: the limit is not a time).</summary>
    public int MaxSteps => _maxSteps;
    /// <inheritdoc cref="MaxSteps"/>
    public double TimeLimit => _timeCap;

    private int _maxSteps;
    private double _timeCap, _tolerance;

    /// <summary>The field for a frame of <paramref name="pixels"/> pixels, reusing <paramref name="last"/>. A
    /// masked pass keeps the other pixels' values. <paramref name="timeCap"/>: NaN when the family's limit is
    /// not a time.</summary>
    public static TrustField Begin(TrustField? last, int pixels, int maxSteps, double timeCap, double tolerance,
                                   string? driftOf, bool masked)
    {
        var f = last ?? new TrustField();
        bool fresh = f.Flags.Length != pixels;
        if (fresh) f.Flags = new TrustFlag[pixels];
        int drift = driftOf == null ? 0 : pixels;
        if (f.Drift.Length != drift) { f.Drift = drift == 0 ? Array.Empty<float>() : new float[drift]; fresh = true; }
        if (fresh || !masked) { Array.Clear(f.Flags); Array.Fill(f.Drift, float.NaN); }
        f.DriftOf = driftOf;
        (f._maxSteps, f._timeCap, f._tolerance) = (Math.Max(1, maxSteps), timeCap, tolerance);
        return f;
    }

    /// <summary>Store one traced launch. <paramref name="outcome"/> below 0 = undecided.</summary>
    public void Set(int idx, int outcome, int steps, double time, ReadOnlySpan<double> final, double drift = double.NaN)
    {
        Flags[idx] = outcome >= 0 ? TrustFlag.None : TrustFlag.Undecided | Reason(steps, time, final);
        if (Drift.Length != 0) Drift[idx] = (float)drift;
    }

    /// <summary>Why an undecided launch stopped (<see cref="TrustFlag.None"/> = it reached the time limit). A
    /// launch that took no step had nothing to integrate.</summary>
    private TrustFlag Reason(int steps, double time, ReadOnlySpan<double> final)
    {
        foreach (double v in final) if (!double.IsFinite(v)) return TrustFlag.NonFinite;
        if (steps >= _maxSteps) return TrustFlag.StepCap;
        // A GPU's fp32 clock ends a few parts in 1e7 off the limit.
        return steps > 0 && time < _timeCap * (1 - 1e-5) ? TrustFlag.StepCollapsed : TrustFlag.None;
    }

    /// <summary>The pixel is no launch.</summary>
    public void Skip(int idx)
    {
        Flags[idx] = TrustFlag.NotALaunch;
        if (Drift.Length != 0) Drift[idx] = float.NaN;
    }

    /// <summary>A pixel filled from its block's ring (#2049): the ring's flags, and its drift with the sign flipped. It
    /// was not traced, so <see cref="Spread"/> leaves it out; the overlay marks it with the ring pixel (#2265).</summary>
    public void Fill(int from, int to)
    {
        Flags[to] = Flags[from];
        if (Drift.Length != 0) Drift[to] = -MathF.Abs(Drift[from]);
    }

    /// <summary>|end - start| over |start|, or over <paramref name="size"/> when that is larger: the size of the terms
    /// the quantity adds up, for one that cancels (as the invariants of #2234).</summary>
    public static double Relative(double end, double start, double size = 0)
    {
        double by = Math.Max(Math.Abs(start), size);
        return by > 0 ? Math.Abs(end - start) / by : Math.Abs(end - start);
    }

    /// <summary>The frame's numbers.</summary>
    public FrameTrust Count()
    {
        long launches = 0, undecided = 0, cap = 0, collapsed = 0, bad = 0;
        foreach (var f in Flags)
        {
            if ((f & TrustFlag.NotALaunch) != 0) continue;
            launches++;
            if (f == TrustFlag.None) continue;
            undecided++;
            if ((f & TrustFlag.StepCap) != 0) cap++;
            else if ((f & TrustFlag.StepCollapsed) != 0) collapsed++;
            else if ((f & TrustFlag.NonFinite) != 0) bad++;
        }
        var (n, median, max) = Spread(Drift);
        return new FrameTrust(launches, undecided, null, 0, cap, collapsed, bad, DriftOf, n, median, max, _tolerance);
    }

    /// <summary>Count, median and largest of the measured values (not NaN, not negative). The median is read off a histogram with
    /// 64 bins per power of two (sorting a 4K frame would take longer than some frames), so it is good to about 1 %.</summary>
    public static (long Count, double Median, double Max) Spread(ReadOnlySpan<float> values)
    {
        const int Shift = 17;   // 23 mantissa bits, 6 kept
        var bins = new int[(int.MaxValue >> Shift) + 1];
        long n = 0;
        float max = 0;
        foreach (float v in values)
        {
            if (float.IsNaN(v) || float.IsNegative(v)) continue;
            bins[BitConverter.SingleToInt32Bits(v) >> Shift]++;
            n++;
            if (v > max) max = v;
        }
        if (n == 0) return (0, double.NaN, double.NaN);
        long half = (n + 1) / 2, seen = 0;
        int b = 0;
        while ((seen += bins[b]) < half) b++;
        double median = b == 0 ? 0.0 : BitConverter.Int32BitsToSingle((b << Shift) | (1 << (Shift - 1)));
        return (n, Math.Min(median, max), max);
    }
}
