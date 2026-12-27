// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #1271 - the reference orbits of all four arithmetics are right to a small part of a pixel at the
// deepest zoom each one serves. The measure (the orbit's rounding as one shift of the centre, every
// rounding error taken exactly) is Probes/OdOrbit.cs; report Docs/Technical/OD-Orbit-Accuracy.md.
// It needs no orbit of higher precision, so it also sees an error that all routes share, as the
// quad-double square's was (#2358).

using System;
using System.Linq;
using System.Numerics;
using FracturingFog.FFMath;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S1271ReferenceOrbitAccuracyTests
{
    private const int Steps = 20_000;
    private static readonly FixedPoint F = new(1400);

    // c = -sqrt(3.7): bounded for ever and chaotic; the gap above -3/4: a slow passage, where errors add up longest.
    private static OrbitSite Site(string name) => name == "chaotic"
        ? new("chaotic", OdOrbit.ToOD(F, F.Of(BigFloat.Parse("-1.92353840616713447518553629212133738737818670911196145723233189301084391384945703240068", 600))), OD.Zero)
        : new("gap", new OD(-0.75), new OD(1.50000000012345e-4));

    private static double[] Limbs(OD a) => [a.X0, a.X1, a.X2, a.X3, a.X4, a.X5, a.X6, a.X7];

    private static ShiftResult Measure(OrbitSite c, int limbs, double[][] re, double[][] im, int length, double zoomLog10)
    {
        BigInteger At(double[][] a, int n) => a.Take(limbs).Aggregate(BigInteger.Zero, (s, l) => s + F.Of(l[n]));
        BigInteger Centre(OD v) => Limbs(v).Take(limbs).Aggregate(BigInteger.Zero, (s, l) => s + F.Of(l));
        return OdOrbit.Measure(F, Centre(c.X), Centre(c.Y), length, n => (At(re, n), At(im, n)), Math.Log10(3.5 / 3840) - zoomLog10, followTrueOrbit: false);
    }

    private static double Pixels(FloatExp shift, double zoomLog10) => shift.IsZero ? 0 : Math.Pow(10, shift.Log2Abs() * Math.Log10(2) - Math.Log10(3.5 / 3840) + zoomLog10);

    [Theory]
    [InlineData("chaotic", 2, 25, -100, 0.01)]
    [InlineData("gap", 2, 25, -100, 0.01)]
    [InlineData("chaotic", 4, 50, -205, 1e-9)]
    [InlineData("gap", 4, 50, -205, 1e-9)]
    [InlineData("chaotic", 8, 110, -415, 1e-14)]
    [InlineData("gap", 8, 110, -415, 1e-14)]
    public void The_Orbits_Rounding_Is_A_Small_Part_Of_A_Pixel_At_The_Deepest_Zoom(string site, int limbs, double zoomLog10, double stepLog2, double pixels)
    {
        var c = Site(site);
        double[] x = Limbs(c.X), y = Limbs(c.Y);
        ShiftResult r;
        if (limbs == 2)
        {
            var o = MandelbrotCalculator.ComputeReferenceOrbitDDPublic(x[0], x[1], y[0], y[1], Steps);
            r = Measure(c, 2, [o.Zr, o.ZrLo], [o.Zi, o.ZiLo], o.RefLen, zoomLog10);
        }
        else if (limbs == 4)
        {
            var o = MandelbrotCalculator.ComputeReferenceOrbitQDPublic(x[0], x[1], x[2], x[3], y[0], y[1], y[2], y[3], Steps);
            r = Measure(c, 4, [o.Zr, o.ZrLo, o.ZrX2, o.ZrX3], [o.Zi, o.ZiLo, o.ZiX2, o.ZiX3], o.RefLen, zoomLog10);
        }
        else r = Od(c, MandelbrotCalculator.ComputeReferenceOrbitODPublic(x[0], x[1], x[2], x[3], x[4], x[5], x[6], x[7], y[0], y[1], y[2], y[3], y[4], y[5], y[6], y[7], Steps), zoomLog10);

        Assert.InRange(r.Steps, Steps - 1, Steps);
        Assert.True(r.WorstStepLog2 < stepLog2, $"a single step is off by 2^{r.WorstStepLog2:F1} of its operands");
        Assert.True(Pixels(r.ShiftAny, zoomLog10) < pixels, $"the reference is off by {Pixels(r.ShiftAny, zoomLog10):G3} pixels at 1e{zoomLog10}");
    }

    private static ShiftResult Od(OrbitSite c, MandelbrotCalculator.OrbitOD o, double zoomLog10) => Measure(c, 8,
        [o.Zr, o.ZrLo, o.ZrX2, o.ZrX3, o.ZrX4, o.ZrX5, o.ZrX6, o.ZrX7], [o.Zi, o.ZiLo, o.ZiX2, o.ZiX3, o.ZiX4, o.ZiX5, o.ZiX6, o.ZiX7], o.RefLen, zoomLog10);

    // The measure sees a poor orbit: one kept to about a pixel's worth of digits is off by about a pixel.
    [Fact]
    public void An_Orbit_With_Too_Few_Digits_Is_Seen()
    {
        const double zoom = 100;
        var c = Site("chaotic");
        int bits = (int)((zoom - Math.Log10(3.5 / 3840)) / Math.Log10(2));
        double At(int b) => Pixels(Od(c, OdOrbit.Orbit(F, c, F.Of(c.X), F.Of(c.Y), 2000, b), zoom).ShiftAny, zoom);
        Assert.InRange(At(bits), 0.1, 10);
        Assert.InRange(At(bits + 40), 0.1 * Math.Pow(2, -40), 10 * Math.Pow(2, -40));
    }
}
