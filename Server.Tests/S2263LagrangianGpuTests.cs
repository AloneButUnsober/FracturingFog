// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Scattering;

using Xunit;

namespace FracturingFog.Server.Tests;

// #2263 — the Lagrangian descriptor of the GPU ODE template against the CPU's (skipped without the device),
// on Vulkan, on a small frame of one preset per kind of kernel (--odegpuprobe lagrangian: D3D11 too). The CPU side is checked on its own in
// S2263LagrangianDescriptorTests.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2263LagrangianGpuTests
{
    private readonly ITestOutputHelper _out;
    public S2263LagrangianGpuTests(ITestOutputHelper output) => _out = output;

    private static OdeJobTemplate Job(string preset, LagrangianSettings s)
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == preset);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        return region.FractalType switch
        {
            FractalType.HenonHeilesBasins => HenonHeilesGpu.Job(HenonHeilesScene.Build(p), false, lagrangian: s),
            FractalType.ThreeBodyBasins => ThreeBodyGpu.Job(ThreeBodyScene.Build(p), false, lagrangian: s),
            _ => UserSystemGpu.Job(UserSystemScene.Build(p), false, out _, lagrangian: s)!,
        };
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    public void Vulkan_Gives_The_Cpus_Descriptor(double power)
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k != null) All(k, power);
    }

    private void All(IOdeTraceKernel k, double power)
    {
        if (k.SupportsDouble)
        {
            Check(k, "Henon-Heiles - Exit Basins", 40, 25, power, false);
            Check(k, "Three-Body - Copenhagen Fates", 24, 15, power, false);
            Check(k, "User System - Henon-Heiles Twin", 24, 15, power, false);
            Check(k, "User System - Driven Duffing Sections", 24, 15, power, false);
            Check(k, "User System - Henon Map", 40, 25, power, false);
        }
        Check(k, "Henon-Heiles - Exit Basins", 40, 25, power, true);
        Check(k, "Three-Body - Copenhagen Fates", 24, 15, power, true);
        Check(k, "User System - Driven Duffing Sections", 24, 15, power, true);
        Check(k, "User System - Henon Map", 40, 25, power, true);
    }

    /// <summary>The colour position of a descriptor, 240 ln(1 + M) palette units, within 0.01 of the CPU's
    /// (in fp32 2.5, about a hundredth of a palette, at its coarser tolerance), except on as many launches as move that far on the CPU
    /// itself when the tolerance moves by 1e-12 (fp32: by the fp32 tolerance), twice over, or 1 in 200. The fates are
    /// the plain kernel's.</summary>
    private void Check(IOdeTraceKernel k, string preset, int w, int h, double power, bool single)
    {
        var settings = new LagrangianSettings(8, power, true);
        var c = S2149ChaosGpuTests.For(preset);
        var job = Job(preset, settings);
        bool map = preset.EndsWith("Map");
        (double A, double B) At(int i) => c.View(i % w, i / w, w, h);
        var items = Enumerable.Range(0, w * h).Where(i => c.Launch(At(i).A, At(i).B, new double[16])).ToList();
        void Launches(int first, int n, double[] dst)
        {
            var st = new double[16];
            for (int i = 0; i < n; i++) { c.Launch(At(items[first + i]).A, At(items[first + i]).B, st); Array.Copy(st, 0, dst, i * job.Family.Dimension, job.Family.Dimension); }
        }
        var gpu = job.Trace(k, items.Count, Launches, single, TestContext.Current.CancellationToken);
        Assert.True(gpu != null, $"{preset}: {k.LastError}");
        var plain = k.Trace(c.Plain.Of(items.Count, Launches, single), TestContext.Current.CancellationToken);
        Assert.Null(plain!.ChaosOf(0));
        double limit = (single ? 2.5 : 0.01) / LagrangianColours.PaletteUnits;
        int bad = 0, floor = 0, moved = 0;
        double worst = 0, ratio = 0;
        var rows = new (double F, double B, double Floor)[items.Count];
        Parallel.For(0, items.Count, n =>
        {
            var (a, b) = At(items[n]);
            ChaosValues Cpu(double tol)
            {
                var t = new ChaosTrace().WantLagrangian(settings, tangent: false);
                c.Cpu(a, b, tol, t);
                return t.Values;
            }
            var x = Cpu(1); var y = Cpu(1 + 1e-12);
            rows[n] = (x.LagrangianForward, x.LagrangianBackward, Math.Max(Off(x.LagrangianForward, y.LagrangianForward), Off(x.LagrangianBackward, y.LagrangianBackward)));
        });
        for (int n = 0; n < items.Count; n++)
        {
            var v = gpu!.ChaosOf(n)!.Value;
            Assert.False(v.HasIndicators);
            Assert.Equal((map, map), (double.IsNaN(rows[n].B), double.IsNaN(v.LagrangianBackward)));
            double off = Math.Max(Off(rows[n].F, v.LagrangianForward), map ? 0 : Off(rows[n].B, v.LagrangianBackward));
            if (!(off <= limit)) bad++; else worst = Math.Max(worst, off);
            if (!(rows[n].Floor <= limit)) floor++;
            if (plain.Fate[n] != gpu.Fate[n] || plain.Body[n] != gpu.Body[n]) moved++;
            ratio += v.LagrangianForward;
        }
        _out.WriteLine($"{k.Backend} {(single ? "fp32" : "fp64")} p={power} {preset}: {items.Count} launches, {bad} off (CPU floor {floor}), worst of the rest {worst * LagrangianColours.PaletteUnits:g3} palette units, {moved} fates moved, mean forward {ratio / items.Count:g5}");
        Assert.True(items.Count > 100 && ratio > 0);
        Assert.True(bad <= Math.Max(items.Count / (single ? 25 : 200), 2 * floor), $"{preset}: {bad} of {items.Count} off, CPU floor {floor}");
        Assert.True(moved <= items.Count / (single ? 10 : 50), $"{preset}: {moved} fates differ from the plain kernel's");

        static double Off(double a, double b) => double.IsNaN(a) && double.IsNaN(b) ? 0 : Math.Abs(Math.Log(1 + a) - Math.Log(1 + b));
    }

    /// <summary>Where the passes interrupt a trajectory does not show in the sums (#2350), and the family without the
    /// descriptor is untouched.</summary>
    [Fact]
    public void Any_Pass_Budget_Gives_The_Same_Bits()
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null) return;
        const string preset = "User System - Driven Duffing Sections";
        var c = S2149ChaosGpuTests.For(preset);
        var job = Job(preset, new(8, 0.5, true));
        double[][]? want = null;
        foreach (int budget in new[] { 0, 1, 7, 1000 })
        {
            var got = new List<double[]>();
            foreach (var t in new[] { job, job.Past! })
            {
                var r = k.Trace(new OdeJob
                {
                    Family = t.Family, FamilyParams = t.FamilyParams, RelTol = t.RelTol, AbsTol = t.AbsTol, InitialStep = t.InitialStep, MaxSteps = t.MaxSteps,
                    Count = 60, Single = true, FixedPassBudget = budget == 1 ? 3 : budget,
                    Launches = (first, n, dst) =>
                    {
                        var st = new double[16];
                        for (int i = 0; i < n; i++)
                        {
                            var (a, b) = c.View((first + i) % 10, (first + i) / 10, 10, 6);
                            c.Launch(a, b, st);
                            Array.Copy(st, 0, dst, i * t.Family.Dimension, t.Family.Dimension);
                        }
                    },
                }, TestContext.Current.CancellationToken);
                Assert.True(r != null, k.LastError);
                got.Add(r!.Lagrangian!);
            }
            want ??= got.ToArray();
            Assert.Equal(want[0], got[0]); Assert.Equal(want[1], got[1]);
        }
        Assert.DoesNotContain("FAM_DESCRIPTOR", c.Plain.Family.Hlsl);
        Assert.NotEqual(c.Plain.Family.Key, job.Family.Key);
        Assert.NotEqual(job.Family.Key, job.Past!.Family.Key);   // attractors and sections: not in the past
        Assert.Null(Job("User System - Henon Map", new(8, 0, true)).Past);
    }
}
