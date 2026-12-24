// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2235 — the fixed-step methods of a system text on the GPU ODE template (FAM_FIXED). The reference is the CPU
// integrator, which S2235MethodTests holds to checks of its own (order of convergence, area, exact solutions). Here:
//   • trajectory by trajectory on Vulkan, fp32 and fp64 (FixedStepGpuCheck; D3D11 is the probe's, --odegpuprobe fixed);
//   • the clock: twenty thousand equal steps in fp32 must end at the same time as in fp64 (the compensated sum);
//   • what stays on the CPU says why, and a text without a method keeps the shader it had.

using System;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2235FixedStepGpuTests
{
    private readonly ITestOutputHelper _out;
    public S2235FixedStepGpuTests(ITestOutputHelper o) => _out = o;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Each_Launch_Takes_The_Same_Steps_As_On_The_Cpu_When_Present(bool single)
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || (!single && !k.SupportsDouble)) return;
        var (lines, failures) = FixedStepGpuCheck.Check(k, single, TestContext.Current.CancellationToken);
        foreach (string line in lines) _out.WriteLine(line);
        Assert.Equal(FixedStepGpuCheck.Systems.Count, lines.Count);
        Assert.True(failures == 0, string.Join('\n', lines));
    }

    [Fact]
    public void The_Clock_Of_Many_Equal_Steps_Does_Not_Drift_In_Single_Precision_When_Present()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null) return;
        // 20,000 steps of 0.01. The first component is the time the equations see: q' = 1, so q ends at q0 + 200, and the
        // exit is at the time itself.
        var scene = FixedStepGpuCheck.Scene("state q p\nq' = p\np' = -q + 0*t\nmethod verlet step 0.01\nexit 0 if t >= 199.995", 500);
        var launches = FixedStepGpuCheck.Launches(scene, 3);
        var r = k.Trace(FixedStepGpuCheck.JobOf(scene, true, launches), TestContext.Current.CancellationToken);
        Assert.True(r != null, k.LastError);
        for (int i = 0; i < launches.Count; i++)
        {
            var g = UserSystemGpu.OutcomeOf(scene, r!, i);
            Assert.Equal(0, g.Gate);
            Assert.Equal(20_000, g.Steps);
            Assert.InRange(Math.Abs(g.Time - 200.0), 0, 5e-5);   // a plain float sum of these steps is off by thousandths
        }
        float plain = 0;
        for (int i = 0; i < 20_000; i++) plain += 0.01f;
        Assert.True(Math.Abs(plain - 200.0) > 1e-3, $"the plain sum ends at {plain}");
    }

    [Fact]
    public void What_Stays_On_The_Cpu_Says_Why()
    {
        var scene = FixedStepGpuCheck.Scene(FixedStepGpuCheck.Systems[0].Text, 20);
        Assert.NotNull(UserSystemGpu.Job(scene, true, out var none));
        Assert.Null(none);
        Assert.Null(UserSystemGpu.Job(scene, true, out var chaos, chaos: true));
        Assert.Contains("fixed-step method", chaos);
        Assert.Null(UserSystemGpu.Job(scene, true, out var ground, lagrangian: new LagrangianSettings()));
        Assert.Contains("fixed-step method", ground);
    }

    [Fact]
    public void Only_A_Text_With_A_Method_Gets_The_Fixed_Step_Kernel()
    {
        string Hlsl(string t) => UserSystemGpu.For(UserSystemModel.For(t)).Family!.Hlsl;
        string plain = "state q p\nq' = p\np' = -sin(q)";
        Assert.DoesNotContain("FamStep", Hlsl(plain));
        Assert.DoesNotContain("FAM_FIXED", Hlsl(plain));
        foreach (string m in new[] { "verlet", "symplectic4", "midpoint" })
            Assert.Contains("#define FAM_FIXED 1", Hlsl($"{plain}\nmethod {m} step 0.1"));
        Assert.Equal(3, UserSystemGpu.For(UserSystemModel.For($"{plain}\nsection every 1\nmethod verlet step 0.1")).Family!.Channels);
        Assert.Equal(2, UserSystemGpu.For(UserSystemModel.For($"{plain}\nsection every 1")).Family!.Channels);
    }
}
