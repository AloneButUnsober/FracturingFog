// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2280 — a GPU Dormand–Prince step whose stages hold NaN is rejected, as the C# integrator
// rejects it (GpuNanStepCheck). Independent checks:
//   • the ODE template: rate NaN past y = 1.5, launched at 1 with h = 1, one step allowed. The first try
//     must be rejected and the second (h = 0.2, every stage below 1.5) accepted: t = 0.2, y = 1.2, as the
//     arithmetic gives, in fp32 and fp64, unrolled and stage-loop forms (#2163 held fp64 only);
//   • the kernel source tests finiteness through the always-zero cbuffer word (GpuFiniteSource),
//     declares that word in its cbuffer, and keeps no v - v test.
// Vulkan runs here; D3D11 hardware and WARP run in --odegpuprobe nanstep (the
// test project cannot load the Windows-only backend). The GT 710 machine never showed the fold; the
// RTX 5080 did (#2280), so a pass here is a regression check, and the RTX 5080 run is the sign-off.

using System.Text.RegularExpressions;
using System.Threading;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Rendering;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2280NanStepTests
{
    private readonly ITestOutputHelper _out;
    public S2280NanStepTests(ITestOutputHelper o) => _out = o;

    [Fact]
    public void A_Step_With_A_Nan_Stage_Is_Rejected_By_The_Ode_Template_In_Every_Precision_And_Form()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null) return;   // no Vulkan device
        var (lines, failures) = GpuNanStepCheck.CheckOde(k, TestContext.Current.CancellationToken);
        _out.WriteLine(k.DeviceName);
        foreach (var line in lines) _out.WriteLine(line);
        Assert.True(failures == 0, string.Join("\n", lines));
    }

    [Fact]
    public void The_Expected_Ode_Outcome_Is_What_The_Arithmetic_Gives()
    {
        // The verdict's reference, worked by hand: Dormand–Prince stage 4 sits at y = 1 + (4/5) h while the
        // rate is 1, so h = 1 reaches 1.8 (NaN rate: rejected, factor 0.2); at h = 0.2 every stage lies at or
        // below 1.2, under 1.5, and a constant rate integrates exactly: t = 0.2, y = 1.2.
        Assert.True(1.0 + 0.8 * 1.0 > 1.5);
        Assert.True(1.0 + 0.2 < 1.5);
        var r = new OdeResult(1, 1, 0);
        r.Steps[0] = 1; r.T[0] = 0.2; r.Final[0] = 1.2;
        Assert.Null(GpuNanStepCheck.OdeVerdict(r, single: false));
        r.Final[0] = double.NaN;
        Assert.NotNull(GpuNanStepCheck.OdeVerdict(r, single: true));
        r.Final[0] = 1.2; r.T[0] = 1.0;
        Assert.NotNull(GpuNanStepCheck.OdeVerdict(r, single: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_Kernels_Test_Finiteness_Through_The_Always_Zero_Word(bool dbl)
    {
        string ode = OdeKernelSource.Build(GpuNanStepCheck.OdeFamilyHlsl, 1, 0, dbl);
        foreach (var (name, src) in new[] { ("ODE template", ode) })
        {
            Assert.Contains(GpuFiniteSource.Hlsl, src);
            Assert.Matches(new Regex(@"cbuffer\s+\w+\s*:\s*register\(b0\)\s*\{[^}]*\buint\s+" + GpuFiniteSource.ZeroWord + @"\s*;"), src);
            string code = Regex.Replace(src, @"//[^\n]*", "");
            Assert.DoesNotMatch(new Regex(@"\bv\s*-\s*v\s*=="), code);
            Assert.Equal(2, Regex.Matches(code, @"\bbool\s+Finite\s*\(").Count);   // the helper's float and double forms only
            _out.WriteLine($"{name} ({(dbl ? "fp64" : "fp32")}): Finite through {GpuFiniteSource.ZeroWord}");
        }
    }
}
