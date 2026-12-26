// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// S2149ChaosGpuTests.cs (#2149) — the chaos indicators of the GPU ODE template against the CPU's, on
// Vulkan in double precision (skipped without such a device): every ported family on a small frame of
// one of its presets. The CPU side is checked independently in S2149ChaosIndicatorTests. The probe
// (--odegpuprobe chaos) covers more presets, D3D11 and single precision.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Calculators;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Scattering;

using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2149ChaosGpuTests
{
    private readonly ITestOutputHelper _out;
    public S2149ChaosGpuTests(ITestOutputHelper output) => _out = output;

    internal delegate bool LaunchFn(double a, double b, double[] state);
    internal delegate int CpuFn(double a, double b, double tolScale, ChaosTrace? chaos);
    internal sealed record Case(Func<int, int, int, int, (double, double)> View, LaunchFn Launch, CpuFn Cpu, OdeJobTemplate Plain, OdeJobTemplate Chaos);

    internal static Case For(string preset)
    {
        var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == preset);
        FractalParameters Params(double tol)
        {
            var p = new FractalParameters();
            region.Params!.ApplyTo(p);
            p.HenonHeilesTolerance *= tol; p.ThreeBodyTolerance *= tol; p.SpinBinTolerance *= tol; p.MagBhTolerance *= tol;
            p.MixTolerance *= tol; p.BhRingTolerance *= tol; p.UserSysTolerance *= tol;
            return p;
        }
        double cx = region.CenterX, cy = region.CenterY, z = region.Zoom;
        var q = Params(1);
        switch (region.FractalType)
        {
            case FractalType.HenonHeilesBasins:
            {
                var s = HenonHeilesScene.Build(q); var s2 = HenonHeilesScene.Build(Params(1 + 1e-12));
                return new((x, y, w, h) => HenonHeilesCalculator.PlaneAt(x + 0.5, y + 0.5, w, h, cx, cy, z),
                    (a, b, st) => s.LaunchState(a, b, st) && st[0] * st[0] + st[1] * st[1] <= 4.0,
                    (a, b, t, c) => (t == 1 ? s : s2).Trace(a, b, new double[4], c).Exit, HenonHeilesGpu.Job(s, false), HenonHeilesGpu.Job(s, false, true));
            }
            case FractalType.ThreeBodyBasins:
            {
                var s = ThreeBodyScene.Build(q); var s2 = ThreeBodyScene.Build(Params(1 + 1e-12));
                return new((x, y, w, h) => ThreeBodyCalculator.PlaneAt(x + 0.5, y + 0.5, w, h, cx, cy, z),
                    (a, b, st) => s.LaunchState(a, b, st) && a * a + b * b <= s.EscapeRadius * s.EscapeRadius,
                    (a, b, t, c) => (t == 1 ? s : s2).Trace(a, b, new double[4], c).Gate, ThreeBodyGpu.Job(s, false), ThreeBodyGpu.Job(s, false, true));
            }
            case FractalType.SpinningBinaryBasins:
            {
                var s = SpinningBinaryScene.Build(q); var s2 = SpinningBinaryScene.Build(Params(1 + 1e-12));
                return new((x, y, w, h) => SpinningBinaryCalculator.PlaneAt(x + 0.5, y + 0.5, w, h, cx, cy, z),
                    (a, b, st) => { s.LaunchState(a, b, st); return true; },
                    (a, b, t, c) => (t == 1 ? s : s2).Trace(a, b, new double[SpinningBinarySystem.StateSize], c).Gate,
                    SpinningBinaryGpu.Job(s, false), SpinningBinaryGpu.Job(s, false, true));
            }
            case FractalType.MagnetisedBlackHole:
            {
                var s = MagnetisedBhScene.Build(q); var s2 = MagnetisedBhScene.Build(Params(1 + 1e-12));
                return new((x, y, w, h) => MagnetisedBlackHoleCalculator.PlaneAt(x + 0.5, y + 0.5, w, h, cx, cy, z),
                    (a, b, st) => MagnetisedBhGpu.Launch(s, a, b, st),
                    (a, b, t, c) => (t == 1 ? s : s2).Trace(a, b, new double[MagnetisedBhGpu.StateSize], c).Gate,
                    MagnetisedBhGpu.Job(s, false), MagnetisedBhGpu.Job(s, false, true));
            }
            case FractalType.MixmasterBasins:
            {
                var s = MixmasterScene.Build(q); var s2 = MixmasterScene.Build(Params(1 + 1e-12));
                return new((x, y, w, h) => MixmasterCalculator.PlaneAt(x + 0.5, y + 0.5, w, h, cx, cy, z),
                    (a, b, st) => s.LaunchState(a, b, st),
                    (a, b, t, c) => (t == 1 ? s : s2).Trace(a, b, new double[MixmasterGpu.StateSize], c).Gate, MixmasterGpu.Job(s), MixmasterGpu.Job(s, true));
            }
            case FractalType.BlackHoleRingOrbits:
            {
                var s = BhRingScene.Build(q); var s2 = BhRingScene.Build(Params(1 + 1e-12));
                var lam = new System.Collections.Concurrent.ConcurrentDictionary<double, double>();
                bool Launch(double r, double ur, double[] st)
                {
                    double l = lam.GetOrAdd(r, x => x > BhRingSystem.CaptureR ? s.EquatorLambda(x) : double.NaN);
                    return double.IsFinite(l) && s.LaunchState(r, ur, st, l);
                }
                return new((x, y, w, h) => BlackHoleRingCalculator.PlaneAt(x + 0.5, y + 0.5, w, h, cx, cy, z, s.VelocityScale), Launch,
                    (a, b, t, c) =>
                    {
                        var st = new double[16];
                        Launch(a, b, st);
                        var scene = t == 1 ? s : s2;
                        var sys = scene.System(scene.FateTime);
                        var settings = scene.Settings;
                        c?.Begin(scene.Tangent, st);
                        ChaosIntegrator.Trace(ref sys, st, in settings, c);
                        return sys.Gate;
                    }, BlackHoleRingGpu.Job(s), BlackHoleRingGpu.Job(s, true));
            }
            default:
            {
                Assert.Equal(FractalType.UserSystemBasins, region.FractalType);
                var s = UserSystemScene.Build(q); var s2 = UserSystemScene.Build(Params(1 + 1e-12));
                double nudge = s.Model.IsMap ? 1e-12 : 0;   // a map has no tolerance: its launch moves instead
                return new((x, y, w, h) => UserSystemCalculator.PlaneAt(x + 0.5, y + 0.5, w, h, cx, cy, z),
                    (a, b, st) => s.NeedsIntegration(a, b, st),
                    (a, b, t, c) => (t == 1 ? s : s2).Trace(t == 1 ? a : a * (1 + nudge), b, new double[16], c).Gate,
                    UserSystemGpu.Job(s, false, out _)!, UserSystemGpu.Job(s, false, out _, true)!);
            }
        }
    }

    /// <summary>The #2049 pass rule for the values: on pixels whose neighbours share their fate, all three
    /// indicators within one grey level of the CPU's, except on at most 1 in 10,000 or twice as many as
    /// change on the CPU itself when the tolerance moves by 1e-12. And the orbit is the plain kernel's.</summary>
    [Theory]
    [InlineData("Henon-Heiles - Exit Basins", 48, 30)]
    [InlineData("Three-Body - Copenhagen Fates", 24, 15)]
    [InlineData("Spinning Binary - Conservative Close-Up", 9, 6)]
    [InlineData("Magnetised Black Hole - Kick Basins", 24, 15)]
    [InlineData("Mixmaster - Anisotropy Plane", 16, 10)]
    [InlineData("Black Hole + Ring - Fates", 12, 8)]
    [InlineData("User System - Henon-Heiles Twin", 48, 30)]
    [InlineData("User System - Driven Duffing Sections", 24, 15)]
    [InlineData("User System - Henon Map", 48, 30)]
    public void Vulkan_Fp64_Gives_The_Cpus_Indicators(string preset, int w, int h)
    {
        using var k = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (k == null || !k.SupportsDouble) return;   // no Vulkan fp64 device
        var c = For(preset);
        var items = new List<int>();
        var fate = new int[w * h];
        (double A, double B) At(int i) => c.View(i % w, i / w, w, h);
        for (int i = 0; i < w * h; i++)
            if (c.Launch(At(i).A, At(i).B, new double[16])) items.Add(i); else fate[i] = -2;
        static double[] Places(ChaosValues v) => new[] { (ChaosIndicator.Megno, v.Megno), (ChaosIndicator.Fli, v.Fli), (ChaosIndicator.Ftle, v.Ftle) }
            .Select(e => ChaosColours.Position(e.Item1, e.Item2)).ToArray();
        static double Off(double[] a, double[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Max();
        var cpu = new double[items.Count][];
        var floor = new double[items.Count];
        Parallel.For(0, items.Count, n =>
        {
            var trace = ChaosTrace.ForThread.Clear();
            var (a, b) = At(items[n]);
            fate[items[n]] = c.Cpu(a, b, 1, trace);
            cpu[n] = Places(trace.Values);
            c.Cpu(a, b, 1 + 1e-12, trace);
            floor[n] = Off(cpu[n], Places(trace.Values));
        });
        OdeResult Run(OdeJobTemplate t)
        {
            var r = k.Trace(new OdeJob
            {
                Family = t.Family, FamilyParams = t.FamilyParams, RelTol = t.RelTol, AbsTol = t.AbsTol,
                InitialStep = t.InitialStep, MaxSteps = t.MaxSteps, Count = items.Count, Single = false,
                Launches = (first, n, dst) =>
                {
                    var st = new double[16];
                    for (int i = 0; i < n; i++) { c.Launch(At(items[first + i]).A, At(items[first + i]).B, st); Array.Copy(st, 0, dst, i * t.Family.Dimension, t.Family.Dimension); }
                },
            }, TestContext.Current.CancellationToken);
            Assert.True(r != null, k.LastError);
            return r!;
        }
        var chaos = Run(c.Chaos);
        var plain = Run(c.Plain);
        Assert.Null(plain.Chaos);
        Assert.NotNull(chaos.Chaos);
        bool Interior(int i)
        {
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = i % w + dx, y = i / w + dy;
                    if (x < 0 || y < 0 || x >= w || y >= h || fate[y * w + x] != fate[i]) return false;
                }
            return true;
        }
        // A launch so close to a fate boundary that the CPU changes its fate too, when it moves by a part in 1e13 to 1e11.
        bool OnABoundary(int n)
        {
            var (a, b) = At(items[n]);
            for (int i = 0; i < 48; i++)
            {
                double e = (i % 2 == 0 ? 1 : -1) * 1e-13 * Math.Pow(10, i / 24.0);
                if (c.Cpu(i % 4 < 2 ? a * (1 + e) : a, i % 4 < 2 ? b : b * (1 + e), 1, ChaosTrace.ForThread.Clear()) != fate[items[n]]) return true;
            }
            return false;
        }
        int interior = 0, bad = 0, floorBad = 0, moved = 0, unexplained = 0;
        const double step = 1.0 / 255;
        for (int n = 0; n < items.Count; n++)
        {
            if (plain.Fate[n] != chaos.Fate[n] || plain.Body[n] != chaos.Body[n]) { moved++; if (!OnABoundary(n)) unexplained++; }
            if (!Interior(items[n])) continue;
            interior++;
            if (!(Off(cpu[n], Places(chaos.Chaos![n])) <= step)) bad++;
            if (!(floor[n] <= step)) floorBad++;
        }
        _out.WriteLine($"{preset}: {items.Count} traced, {interior} interior, {bad} off (CPU floor {floorBad}), {moved} fates moved, {unexplained} of them away from a fate boundary");
        Assert.True(interior > 0);
        Assert.True(bad <= Math.Max(interior / 10000, 2 * floorBad), $"{bad} of {interior} interior launches off, CPU floor {floorBad}");
        Assert.True(unexplained <= items.Count / 50, $"{unexplained} fates differ from the plain kernel's, away from a fate boundary ({moved} in all)");
    }

    /// <summary>A family without the tangent compiles to the kernel it had: nothing of #2149 is in its text
    /// before the template's own FAM_TANGENT blocks, and a chaos job is another family with its own key.</summary>
    [Fact]
    public void The_Tangent_Is_Its_Own_Kernel()
    {
        foreach (var (plain, chaos) in new[]
        {
            (HenonHeilesGpu.Family, TangentHlsl.HenonHeiles), (ThreeBodyGpu.Family, TangentHlsl.ThreeBody),
            (SpinningBinaryGpu.Family, TangentHlsl.SpinningBinary), (MagnetisedBhGpu.Family, TangentHlsl.MagnetisedBh),
            (MixmasterGpu.Family, TangentHlsl.Mixmaster), (BlackHoleRingGpu.Family, TangentHlsl.BlackHoleRing),
        })
        {
            Assert.False(plain.Tangent);
            Assert.True(chaos.Tangent);
            Assert.NotEqual(plain.Key, chaos.Key);
            Assert.Equal((plain.Dimension, plain.Channels), (chaos.Dimension, chaos.Channels));
            Assert.DoesNotContain("FAM_TANGENT", plain.Hlsl);
            Assert.Contains("#define FAM_TANGENT 1", chaos.Hlsl);
            Assert.Contains(plain.Hlsl.Trim(), chaos.Hlsl);
        }
    }
}
