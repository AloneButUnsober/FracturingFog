// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2349 — the GPU ODE template's step controller when the error estimate is tiny. A state that decays to
// zero (y' = -y, step cap 0.01) has an error below the smallest float after t ~ 80; the double kernel's
// float seed for err^(-1/5) was then infinite, the next step not a number, and the trace ended there.
// Check: y' = -y runs to its time limit of 200, whose exact end is y0 exp(-200), in the 20,000 capped
// steps it takes, in fp32 and fp64, and with the stage-loop form of the integrator too.

using System;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Rendering;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2349OdeTinyErrorTests
{
    private static OdeFamily Decay(bool stageLoop) => new("Test.Decay" + (stageLoop ? ".loop" : ""), 1, 0,
        (stageLoop ? "#define FAM_STAGE_LOOP 1\n" : "") + """
void FamDeriv(REAL y[DIM], out REAL dy[DIM]) { dy[0] = -y[0]; }
REAL FamMaxStep(REAL y[DIM]) { return RL(0.01); }
void FamInit(REAL y[DIM], inout REAL ch[NCH]) { }
void FamObserve(REAL y[DIM], REAL h, inout REAL ch[NCH]) { }
int FamClassify(REAL y[DIM], REAL t, REAL ch[NCH], out int body) { body = 7; return t >= FP(0) ? 3 : 0; }
""");

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_State_That_Decays_To_Zero_Runs_To_Its_Time_Limit_When_Present(bool single, bool stageLoop)
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || (!single && !k.SupportsDouble)) return;
        const double limit = 200;
        var r = k.Trace(new OdeJob
        {
            Family = Decay(stageLoop), FamilyParams = new[] { limit }, RelTol = 1e-8, AbsTol = 1e-11, InitialStep = 0.01,
            MaxSteps = 40_000, Count = 3, Single = single,
            Launches = (first, n, dst) => { for (int i = 0; i < n; i++) dst[i] = first + i - 1.0; },   // -1, 0, 1
        }, TestContext.Current.CancellationToken);
        Assert.True(r != null, k.LastError);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(7, r!.Body[i]);   // the family's own time-limit label, not a trace that broke off
            Assert.InRange(r.T[i], limit, limit + 0.011);
            Assert.InRange(r.Steps[i], 19_990, 20_010);
            Assert.True(Math.Abs(r.Final[i] - (i - 1) * Math.Exp(-limit)) < 1e-30, $"{r.Final[i]:R}");
        }
    }
}
