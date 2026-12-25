// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2371 / #2372 / #2377 — the paths of a generated calculator agree with each other and with the live view on two points
// they did not: an iterate that is not a number, and the unit of the smooth count.

using System;
using System.Linq;
using System.Threading;
using FracturingFog.CalculatorGen;
using FracturingFog.Calculators;
using FracturingFog.Calculators.Generated;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2371GeneratedLoopParityTests(ITestOutputHelper output)
{
    private const int W = 98, H = 72, Iter = 100;   // two columns past the last group of four

    private static IGeneratedCalculator Hot(string dsl, double zoom, Action<dynamic>? set = null)
    {
        var r = CalculatorGenHotLoad.TryCompileAndLoad(dsl, "S2371Hot");
        Assert.True(r.Ok, r.Error);
        var c = (IGeneratedCalculator)Activator.CreateInstance(r.CalculatorType!, W, H)!;
        c.CenterX = -0.4; c.CenterY = 0; c.Zoom = zoom; c.MaxIterations = Iter;
        c.ColorMap = new HsvPalette();
        set?.Invoke(c);
        c.Calculate(CancellationToken.None);
        return c;
    }

    [Theory]
    [InlineData("c/z + z^2")]
    [InlineData("exp(z)/z + c")]
    public void A_Pixel_That_Is_Not_A_Number_Is_In_Set_On_Every_Column(string dsl)
    {
        var live = new UserEquationCalculator(W, H)
        {
            CenterX = -0.4, Zoom = 0.5, MaxIterations = Iter, ColorMap = new HsvPalette(),
            FractalParameters = new FractalParameters { UserEquationSource = dsl },
        };
        live.Compile(dsl);
        live.Calculate(CancellationToken.None);
        Assert.All(live.IterationBuffer, n => Assert.Equal(Iter, n));   // precondition: 0/0 at the first step
        var c = Hot(dsl, 0.5);
        Assert.Equal(live.IterationBuffer, c.AdaptiveAaIterations!);
        Assert.Equal(live.ColorBuffer, c.ColorBuffer);
        Assert.DoesNotContain(((dynamic)c).SmoothBuffer as float[] ?? [], float.IsNaN);
    }

    // #2377 — prev inside a partial derivative: the BLA body read names the template does not declare there.
    [Theory]
    [InlineData("z^2*prev + c", 1.2)]
    [InlineData("z*exp(prev) + c", 0.5)]
    [InlineData("sin(z)*prev + c", 0.8)]
    public void An_Equation_That_Multiplies_Prev_Compiles(string dsl, double zoom)
    {
        var live = new UserEquationCalculator(W, H)
        {
            CenterX = -0.4, Zoom = zoom, MaxIterations = Iter, ColorMap = new HsvPalette(),
            FractalParameters = new FractalParameters { UserEquationSource = dsl, EscapeRadius = 512 },   // the generated radius
        };
        live.Compile(dsl);
        live.Calculate(CancellationToken.None);
        int escaped = live.IterationBuffer.Count(n => n < Iter);
        Assert.InRange(escaped, 500, W * H - 200);   // precondition
        int[] got = Hot(dsl, zoom).AdaptiveAaIterations!;
        int same = Enumerable.Range(0, W * H).Count(i => got[i] == live.IterationBuffer[i]);
        output.WriteLine($"{dsl}: {escaped} escaped, {same} of {W * H} counts equal");
        Assert.True(same > W * H * 99 / 100, $"{same} of {W * H}");   // rounding decides a chaotic pixel
    }

    [Theory]
    [InlineData("z^3 + c*z + c", false)]
    [InlineData("z^3 + c*z + c", true)]
    [InlineData("z^2 + c + 0.3*prev", false)]
    [InlineData("conj(z)^2 + c", true)]
    public void The_Smooth_Count_Has_One_Unit_On_Every_Path(string dsl, bool quad)
    {
        var sp = Hot(dsl, 1.0);
        var hp = Hot(dsl, 1.0, d =>
        {
            d.UseEngine = false; d.UsePerturbation = false; d.DdDeltaZoomThreshold = 0.0;
            if (quad) d.QdDirectZoomThreshold = 0.0;
        });
        Assert.Equal(quad ? "QD-HP" : "DD-HP", (string)((dynamic)hp).LastPrecisionLabel);
        float[] a = ((dynamic)sp).SmoothBuffer, b = ((dynamic)hp).SmoothBuffer;
        int[] n = sp.AdaptiveAaIterations!, m = hp.AdaptiveAaIterations!;
        var both = Enumerable.Range(0, a.Length).Where(i => n[i] < Iter && n[i] == m[i]).ToArray();
        Assert.True(both.Length > 1000, "precondition: escaped pixels");
        // 99 in 100: a chaotic pixel may leave with another |z| in double than in more digits.
        var d = both.Select(i => (double)Math.Abs(a[i] - b[i])).Order().ToArray();
        output.WriteLine($"{dsl}: {both.Length} escaped, difference median {d[d.Length / 2]:G3}, 99 % {d[d.Length * 99 / 100]:G3}, largest {d[^1]:G3}");
        Assert.True(d[d.Length / 2] < 1e-4 && d[d.Length * 99 / 100] < 1e-2);
    }
}
