// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2163 — Physics DSL P4: the software double library (Rendering.D3D/SoftDoubleSource.cs, FDLIBM
// ports) and the fp64 GPU route it opens. Independent checks:
//   • every library function against .NET Math on random arguments (SoftDoubleCheck.Inputs) in
//     ulps, on a real GPU (Vulkan here; D3D11 hardware and WARP by --odegpuprobe functions), each
//     within its stated bound (SoftDoubleCheck.Bound), plus the special values .NET defines
//     (±0, ±∞, NaN) exactly;
//   • the host-side helpers (ulp distance) on known pairs.
// Vulkan runs here (DXC); D3D11 (FXC) is checked by the probe (the test project cannot load the
// Windows-only backend).

using System;
using FracturingFog.Calculators.Gpu;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2163SoftDoubleTests
{
    private readonly ITestOutputHelper _out;
    public S2163SoftDoubleTests(ITestOutputHelper o) => _out = o;

    private static FracturingFog.Rendering.Vulkan.OdeVulkanKernel? Vulkan()
        => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();

    [Fact]
    public void Ulp_Distance_Counts_Representable_Steps()
    {
        Assert.Equal(0, SoftDoubleCheck.Ulps(0.0, -0.0));
        Assert.Equal(1, SoftDoubleCheck.Ulps(1.0, Math.BitIncrement(1.0)));
        Assert.Equal(2, SoftDoubleCheck.Ulps(Math.BitDecrement(0.0), Math.BitIncrement(0.0)));
        Assert.Equal(0, SoftDoubleCheck.Ulps(double.NaN, double.NaN));
        Assert.Equal(long.MaxValue, SoftDoubleCheck.Ulps(double.NaN, 1.0));
        Assert.Equal(0, SoftDoubleCheck.Ulps(double.PositiveInfinity, double.PositiveInfinity));
    }

    [Fact]
    public void Every_Function_Matches_Math_Within_Its_Bound_On_Vulkan_When_Present()
    {
        using var k = Vulkan();
        if (k == null || !k.SupportsDouble) return;
        var reports = SoftDoubleCheck.Measure(k, 20000, seed: 2163);
        Assert.True(reports != null, k.LastError);
        foreach (var r in reports!)
            _out.WriteLine($"{r.Function,-6} max {r.MaxUlps} ulp (at {r.MaxAt:R}), over bound {r.OverBound}/{r.Count}; bound {SoftDoubleCheck.Bound(r.Function)} ulp over {SoftDoubleCheck.RangeText(r.Function)}");
        foreach (var r in reports)
            Assert.True(r.OverBound == 0, $"{r.Function}: {r.OverBound} of {r.Count} past {SoftDoubleCheck.Bound(r.Function)} ulp (max {r.MaxUlps} at {r.MaxAt:R})");
    }

    [Fact]
    public void Special_Values_Match_Math_On_Vulkan_When_Present()
    {
        using var k = Vulkan();
        if (k == null || !k.SupportsDouble) return;
        var bad = SoftDoubleCheck.SpecialMismatches(k);
        Assert.True(bad != null, k.LastError);
        foreach (var s in bad!) _out.WriteLine(s);
        Assert.Empty(bad);
    }
}
