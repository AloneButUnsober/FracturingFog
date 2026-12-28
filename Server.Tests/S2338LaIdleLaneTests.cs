// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2338 — the 4-lane LA evaluator (#1628) read past the end of the reference orbit. A row
// that has handed out its last pixel leaves lanes without one; those lanes' reference index
// went up by one with every step the others still took, and nothing brought it back, because
// the "reference used up" test was masked to the lanes that hold a pixel. What they read was
// thrown away, so the picture was right and the only symptom was an access violation, on the
// rare occasion that the memory past the orbit was not mapped (three full suite runs:
// 2026-12-12, 2026-12-22 and 2026-12-28).
//
// The view is the whole period-3 minibrot of S1804 ("minibrot3 whole", the case that was
// running at the third crash): its reference is four values long, its interior pixels stay in
// the plain tail to the cap, and every row ends with lanes waiting for them.

using System;
using System.Linq;
using System.Runtime.Intrinsics.X86;
using System.Threading;
using FracturingFog.Models;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(MandelbrotGpuStaticsCollection.Name)]   // writes DeepPeriodicity
public sealed class S2338LaIdleLaneTests(ITestOutputHelper output) : IDisposable
{
    public void Dispose() => MandelbrotCalculator.DeepPeriodicity = true;

    private static MandelbrotCalculator Render(int maxIter, bool la4, int w, int h)
    {
        // Off, so interior pixels run to the cap: the longest wait for the idle lanes.
        MandelbrotCalculator.DeepPeriodicity = false;
        var c = new MandelbrotCalculator(w, h)
        {
            Quality = new QualityPreset { Name = "perturb", AllowHighPrecision = true, HPZoomThreshold = 1 },
            CenterX = -1.7548776662466927, CenterXLo = -3.552187509647825e-17, CenterY = 0,
            Zoom = 60, MaxIterations = maxIter, ColorMap = ColorPalette.BuiltIns[0],
            LaMode = DeepLaMode.On, LaSimd = la4,
        };
        c.Calculate(CancellationToken.None);
        return c;
    }

    [Fact]
    public void A_Lane_Without_A_Pixel_Stays_At_The_Start_Of_The_Reference()
    {
        Assert.SkipUnless(Avx2.IsSupported, "AVX2 not available");

        // The old code ran about 10 KB past the orbit here, which is nearly always readable: the
        // check below fails before the next frame could take the test host down.
        var small = Render(3000, la4: true, 24, 16);
        output.WriteLine($"reference {small.ReferenceOrbitLength} values in {small.ReferenceOrbitCapacity}, "
            + $"{small.LastLaWork.PlainSteps} plain steps, idle lanes reached {small.LastLaIdleIndex}");
        Assert.True(small.LastFrameUsedLaSimd, "precondition: the 4-lane path ran");
        Assert.True(small.ReferenceOrbitLength < 10, "precondition: a short reference");
        Assert.True(small.IterationBuffer.Count(i => i >= 3000) > 50, "precondition: pixels that run to the cap");
        Assert.Equal(0, small.LastLaIdleIndex);

        // The cap the old code crashed at every time: about 240,000 values past the orbit.
        const int Deep = 300_000;
        var four = Render(Deep, la4: true, 24, 16);
        var one = Render(Deep, la4: false, 24, 16);
        Assert.True(four.LastFrameUsedLaSimd && !one.LastFrameUsedLaSimd && one.LastFrameUsedLa, "precondition: both evaluators ran");
        Assert.Equal(0, four.LastLaIdleIndex);
        Assert.True(four.IterationBuffer.AsSpan().SequenceEqual(one.IterationBuffer), "iterations differ");
        Assert.True(four.ColorBuffer.AsSpan().SequenceEqual(one.ColorBuffer), "colours differ");
        Assert.True(four.SmoothBuffer.AsSpan().SequenceEqual(one.SmoothBuffer), "smooth differs");
        Assert.True(four.DistanceBuffer.AsSpan().SequenceEqual(one.DistanceBuffer), "distance differs");
        Assert.Equal(one.LastLaWork, four.LastLaWork);
    }
}
