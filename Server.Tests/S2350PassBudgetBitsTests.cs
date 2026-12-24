// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// S2350PassBudgetBitsTests.cs (#2350) — the ODE kernels trace in passes whose step budget follows measured
// times, so where a trajectory is interrupted changes from frame to frame. It must not show: one job traced with
// the steered budget and with small fixed ones gives the same bits, in fp32 and fp64, plain and with the
// tangent equations (#2149). Vulkan here (skipped without a device); --odegpuprobe passes also covers D3D11.

using System;
using System.Collections.Generic;
using System.Linq;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Rendering;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2350PassBudgetBitsTests
{
    private readonly ITestOutputHelper _out;
    public S2350PassBudgetBitsTests(ITestOutputHelper output) => _out = output;

    /// <summary>Every number of item <paramref name="i"/>, as bits.</summary>
    private static long[] Bits(OdeResult r, OdeFamily f, int i)
    {
        var v = new List<double> { r.Fate[i], r.Body[i], r.Steps[i], r.T[i] };
        v.AddRange(r.Final.AsSpan(i * f.Dimension, f.Dimension).ToArray());
        v.AddRange(r.Channels.AsSpan(i * f.Channels, f.Channels).ToArray());
        if (r.Chaos is { } c) { v.Add(c[i].Megno); v.Add(c[i].Fli); v.Add(c[i].Ftle); }
        return v.Select(BitConverter.DoubleToInt64Bits).ToArray();
    }

    [Theory]
    [InlineData("Henon-Heiles - Exit Basins")]                // unrolled stages
    [InlineData("Three-Body - Copenhagen Fates")]
    [InlineData("Spinning Binary - Conservative Close-Up")]
    [InlineData("Magnetised Black Hole - Kick Basins")]       // the stage loop
    [InlineData("Mixmaster - Anisotropy Plane")]              // with segments, which ask for a new first stage
    [InlineData("Black Hole + Ring - Fates")]
    [InlineData("User System - Driven Duffing Sections")]     // a section checked between steps
    [InlineData("User System - Henon Map")]                   // no first stage at all
    public void The_Pass_Budget_Does_Not_Show(string preset)
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null) return;   // no Vulkan device
        const int w = 8, h = 6;
        var c = S2149ChaosGpuTests.For(preset);
        (double A, double B) At(int i) => c.View(i % w, i / w, w, h);
        var items = Enumerable.Range(0, w * h).Where(i => c.Launch(At(i).A, At(i).B, new double[16])).ToArray();
        Assert.True(items.Length > 8, $"{items.Length}");
        foreach (var t in new[] { c.Plain, c.Chaos })
            foreach (bool single in new[] { true, false })
            {
                if (single ? t.DoubleOnly : !k.SupportsDouble) continue;
                OdeResult Run(int budget)
                {
                    var r = k.Trace(new OdeJob
                    {
                        Family = t.Family, FamilyParams = t.FamilyParams, RelTol = single ? Math.Max(1e-6, t.RelTol) : t.RelTol,
                        AbsTol = single ? Math.Max(1e-8, t.AbsTol) : t.AbsTol, InitialStep = t.InitialStep, MaxSteps = Math.Min(t.MaxSteps, 1500),
                        Count = items.Length, Single = single, FixedPassBudget = budget,
                        Launches = (first, n, dst) =>
                        {
                            var st = new double[16];
                            for (int i = 0; i < n; i++) { c.Launch(At(items[first + i]).A, At(items[first + i]).B, st); Array.Copy(st, 0, dst, i * t.Family.Dimension, t.Family.Dimension); }
                        },
                    }, TestContext.Current.CancellationToken);
                    Assert.True(r != null, k.LastError);
                    return r!;
                }
                var whole = Run(0);   // steered (a large fixed budget could pass the GPU timeout on a slow card)
                Assert.Contains(whole.Steps, s => s > 60);   // so the fixed budgets interrupt it
                foreach (int budget in new[] { 50, 11 })
                {
                    var parts = Run(budget);
                    int off = Enumerable.Range(0, items.Length).Count(i => !Bits(whole, t.Family, i).SequenceEqual(Bits(parts, t.Family, i)));
                    _out.WriteLine($"{t.Family.Key} {(single ? "fp32" : "fp64")}, budget {budget}: {off} of {items.Length} launches differ");
                    Assert.Equal(0, off);
                }
            }
    }

    /// <summary>The saved state holds the first stage (two with the tangent), and a fixed budget is a test's
    /// choice only: a job asks for the steered one unless told otherwise.</summary>
    [Fact]
    public void The_State_Has_Room_For_The_First_Stage()
    {
        foreach (bool dbl in new[] { false, true })
        {
            int words = dbl ? 2 : 1;
            Assert.Equal(3 + (2 + 4 + 3 + 4) * words, OdeKernelSource.StateStride(4, 3, dbl));
            Assert.Equal(3 + (2 + 4 + 3 + 4 + OdeKernelSource.ChaosAccumulators + 8) * words, OdeKernelSource.StateStride(4, 3, dbl, tangent: true));
        }
        Assert.Equal(0, new OdeJob { Family = FracturingFog.Scattering.HenonHeilesGpu.Family, FamilyParams = Array.Empty<double>(), Count = 0, Launches = (_, _, _) => { } }.FixedPassBudget);
    }
}
