// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2298 — the shallow double-precision CPU path's SIMD rows (MandelbrotCalculator.
// ComputeRowSP) compared z with its periodicity snapshot only when a window closed
// (16, 32, ... 1024 iterations), so a cycle matched only when its period divided a power
// of two: interiors of period-3+ components ran to the cap (a 96 x 54 period-3 bulb probe
// took 457 s to 50 M iterations). They now compare on every iteration, as the scalar rows
// do (Brent). Checked:
//   • soundness and identity: every pixel of frames full of period-3+ components equals
//     an escape-time reference written here with no periodicity check at all — the
//     escape iteration and final z of each escaped pixel, the cap for each pixel that
//     never escapes, and the zero outputs an in-set pixel gets;
//   • the early-out: interiors of a period-3 bulb, the period-3 minibrot and a period-5
//     bulb at a cap of 100 M finish in seconds, every pixel in set (before the fix:
//     ~45 s for the period-3 frame here, longer under load).

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2298SimdPeriodicityTests(ITestOutputHelper output)
{
    private const double R2 = 512.0 * 512.0;   // MandelbrotCalculator.EscapeRadius²

    private static MandelbrotCalculator Run(int w, int h, double x, double y, double zoom, int cap)
    {
        var c = new MandelbrotCalculator(w, h)
        {
            CenterX = x, CenterY = y, Zoom = zoom, MaxIterations = cap,
            ColorMap = new HsvPalette(), UseGpuCompute = false, SolidRegionSkip = false,
        };
        c.Calculate(CancellationToken.None);
        Assert.Equal("SP", c.LastPrecisionLabel);
        return c;
    }

    // The closed-form cardioid / period-2 bulb test the calculator applies first
    // (exact geometry, not periodicity).
    private static bool InCardioidOrBulb(double cx, double cy)
    {
        double bx = cx + 1.0;
        if (bx * bx + cy * cy <= 0.0625) return true;
        double xm = cx - 0.25, q = xm * xm + cy * cy;
        return q * (q + xm) <= 0.25 * cy * cy;
    }

    // Escape time with no periodicity check: the iteration z escapes at (the cap when it
    // doesn't), and the z it escapes with. Same operation order as the calculator.
    private static (int Iter, double Zr, double Zi) Reference(double cx, double cy, int cap)
    {
        if (InCardioidOrBulb(cx, cy)) return (cap, 0, 0);
        double zr = 0, zi = 0;
        int n;
        for (n = 0; n < cap; n++)
        {
            double zr2 = zr * zr, zi2 = zi * zi;
            if (zr2 + zi2 >= R2) break;
            double nzr = zr2 - zi2 + cx;
            zi = 2.0 * zr * zi + cy;
            zr = nzr;
        }
        return (n, zr, zi);
    }

    [Theory]
    [InlineData("whole set", -0.5, 0.0, 1.0, 3000)]
    [InlineData("period-3 minibrot", -1.7548776662466927, 0.0, 40.0, 4000)]
    [InlineData("period-3 bulb edge", -0.1225611668766536, 0.7448617666197442, 6.0, 3000)]
    [InlineData("seahorse valley", -0.743643887037151, 0.13182590420533, 300.0, 2000)]
    public void Every_Pixel_Equals_An_Escape_Time_Reference_With_No_Periodicity_Check(string name, double x, double y, double zoom, int cap)
    {
        // 161 columns: whole SIMD blocks and a scalar remainder column on 4- and 8-lane hosts.
        const int W = 161, H = 91;
        var c = Run(W, H, x, y, zoom, cap);
        double scale = (3.5 / Math.Max(W, H)) / zoom;   // CalculateDoublePrecision's pixel pitch
        int inSet = 0, costlyInSet = 0;
        for (int py = 0; py < H; py++)
        {
            double cy = y + (py - H * 0.5) * scale;
            for (int px = 0; px < W; px++)
            {
                double cx = x + (px - W * 0.5) * scale;
                int i = py * W + px;
                var (n, zr, zi) = Reference(cx, cy, cap);
                Assert.True(n == c.IterationBuffer[i], $"{name}: pixel ({px},{py}) iterations {c.IterationBuffer[i]}, reference {n}");
                if (n < cap)
                {
                    Assert.Equal((float)zr, c.FinalZrBuffer[i]);
                    Assert.Equal((float)zi, c.FinalZiBuffer[i]);
                }
                else
                {
                    inSet++;
                    if (!InCardioidOrBulb(cx, cy)) costlyInSet++;
                    Assert.Equal(0f, c.SmoothBuffer[i]);
                    Assert.Equal(0f, c.FinalZrBuffer[i]);
                    Assert.Equal(0f, c.FinalZiBuffer[i]);
                    Assert.Equal(0f, c.FinalDrBuffer[i]);
                }
            }
        }
        output.WriteLine($"{name}: {inSet} in set, {costlyInSet} of them outside the cardioid / period-2 bulb");
        // Not vacuous: the views that carry period-3+ interiors have them (the pixels
        // the early-out classifies), and every view has escaped pixels.
        if (name != "seahorse valley") Assert.True(costlyInSet > 100, $"{name}: only {costlyInSet} period-3+ interior pixels");
        Assert.True(inSet < W * H, $"{name}: nothing escaped");
    }

    // A component's nucleus by Newton's method on z_p(c) = 0 from a nearby seed.
    private static (double X, double Y) Nucleus(int period, double x, double y)
    {
        for (int step = 0; step < 60; step++)
        {
            double zr = 0, zi = 0, dr = 0, di = 0;
            for (int k = 0; k < period; k++)
            {
                double ndr = 2 * (zr * dr - zi * di) + 1, ndi = 2 * (zr * di + zi * dr);
                double nzr = zr * zr - zi * zi + x, nzi = 2 * zr * zi + y;
                zr = nzr; zi = nzi; dr = ndr; di = ndi;
            }
            double den = dr * dr + di * di;
            double sx = (zr * dr + zi * di) / den, sy = (zi * dr - zr * di) / den;
            x -= sx; y -= sy;
            if (Math.Abs(sx) + Math.Abs(sy) < 1e-16) break;
        }
        return (x, y);
    }

    [Theory]
    [InlineData("period-3 bulb", 3, -0.1225611668766536, 0.7448617666197442)]
    [InlineData("period-3 minibrot", 3, -1.7548776662466927, 0.0)]
    [InlineData("period-5 bulb (2/5)", 5, -0.5043, 0.5628)]
    public void Period_3_And_Up_Interiors_Take_The_Early_Out(string name, int period, double seedX, double seedY)
    {
        var (x, y) = Nucleus(period, seedX, seedY);
        output.WriteLine($"{name}: nucleus {x:R} {(y < 0 ? "-" : "+")} {Math.Abs(y):R}i");
        const int W = 64, H = 36, Cap = 100_000_000;
        var sw = Stopwatch.StartNew();
        var c = Run(W, H, x, y, 1e5, Cap);
        sw.Stop();
        output.WriteLine($"{name}: {sw.Elapsed.TotalMilliseconds:F0} ms at cap {Cap:N0}");
        Assert.All(c.IterationBuffer, it => Assert.Equal(Cap, it));
        // 2,304 pixels × 1e8 iterations without the early-out: minutes of CPU.
        Assert.True(sw.Elapsed.TotalSeconds < 10, $"{name}: {sw.Elapsed.TotalSeconds:F1} s — the interior ran towards the cap");
    }
}
