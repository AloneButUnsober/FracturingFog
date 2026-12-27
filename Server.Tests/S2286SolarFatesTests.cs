// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2286 — solar-system particle fates, the spike's prototype: three system texts under
// Docs/Technical/SolarFates, run by the User System family. Each check is independent of the texts:
//   - dust.txt's equilibria and critical Jacobi constants equal Zotos 2015's Table 1 (q = 1 - beta = 0.9);
//   - with beta = K = 0 it gives the built-in Three-Body fates;
//   - Poynting-Robertson drag takes a circular orbit into the Sun in the closed-form time a^2/(4K);
//   - a grain released from a circular orbit follows the ellipse of the closed formula, unbound at beta = 1/2;
//   - sun-earth-moon.txt ends where a separate integration in a frame that does not turn ends;
//     without the Sun it keeps the Jacobi constant; its Sun rate obeys Kepler's third law;
//   - the maps have fractal fate boundaries by the basin measures of #2285.

using System;
using System.IO;
using System.Linq;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2286SolarFatesTests
{
    private static string TextOf(string file)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir != null && !File.Exists(Path.Combine(dir, "FracturingFogCLD.sln"))) dir = Path.GetDirectoryName(dir);
        return File.ReadAllText(Path.Combine(dir!, "Docs", "Technical", "SolarFates", file));
    }

    private static FractalParameters Params(string file, double maxTime, params double[] slots)
    {
        var r = new RegionFractalParams
        {
            UserSysText = TextOf(file), UserSysMaxTime = maxTime, UserSysTolerance = 1e-10, UserSysMaxStep = 0.1,
            UserSysInitialStep = 1e-3, UserSysStepBudget = 2_000_000,
        };
        var p = new FractalParameters();
        r.ApplyTo(p);
        for (int k = 0; k < 8; k++) p.SetUserSysSlot(k, k < slots.Length ? slots[k] : double.NaN);
        return p;
    }

    private static UserSystemScene Scene(string file, double maxTime, params double[] slots)
    {
        var s = UserSystemScene.Build(Params(file, maxTime, slots));
        Assert.Null(s.Model.Error);
        return s;
    }

    // dust.txt slots: mu, C, beta, K, rs, rp. dust-release.txt: mu, beta, K, rs, rp, Re.

    [Fact]
    public void Dust_has_the_critical_Jacobi_constants_of_the_literature()
    {
        // Zotos 2015 (arXiv:1512.08676), Table 1, q = 0.9, mu = 1/5.
        double[] want = { 3.551290549, 3.443371379, 3.012826587 };
        var scene = Scene("dust.txt", 1, 0.2, 2.9, 0.1, 0);
        double Fx(double x) { Span<double> s = stackalloc double[scene.Model.Dimension], ds = stackalloc double[scene.Model.Dimension]; s[0] = x; scene.Rates(s, 0, ds); return ds[2]; }
        double Root(double a, double b)
        {
            double fa = Fx(a);
            for (int i = 0; i < 100; i++) { double m = (a + b) / 2, f = Fx(m); if (Math.Sign(f) == Math.Sign(fa)) a = m; else b = m; }
            return (a + b) / 2;
        }
        double[] at = { Root(-0.19, 0.79), Root(0.81, 2.5), Root(-2.5, -0.21) };
        for (int i = 0; i < 3; i++)
        {
            var s = new double[scene.Model.Dimension]; s[0] = at[i];
            Assert.Equal(want[i], scene.EnergyAt(s, 0), 2e-9);
        }
    }

    [Fact]
    public void Dust_without_radiation_is_the_built_in_three_body_problem()
    {
        var scene = Scene("dust.txt", 60, 0.2, 3.2, 0, 0);
        var twin = new ThreeBodyScene(0.2, ThreeBodyView.Fates, 3.2, ThreeBodyLaunch.Retrograde, 0, 0.01, 10, 60, 1e-10, 100);
        int n = 0, same = 0;
        var s = new double[scene.Model.Dimension]; var t = new double[4];
        for (int j = 0; j < 24; j++)
            for (int i = 0; i < 40; i++)
            {
                double x = -1.9 + i * 0.097, y = -1.15 + j * 0.097;
                var a = scene.Trace(x, y, s); var b = twin.Trace(x, y, t);
                Assert.Equal(b.Valid, a.Valid);
                if (!a.Valid) continue;
                n++; if (a.Gate == b.Gate) same++;
            }
        Assert.True(n > 500 && same >= 0.97 * n, $"{same} of {n} fates agree");
    }

    [Theory]
    [InlineData(1e-3)]
    [InlineData(4e-3)]
    public void Drag_brings_a_circular_orbit_into_the_Sun_in_the_closed_form_time(double k)
    {
        // da/dt = -2K/a on a circle (G M = 1, no planet, no pressure): a^2 = a0^2 - 4Kt.
        // K comes from beta/c, and the time a0^2 c/(4 G M beta) is the review's (Moro-Martin 2013, sec. 5.4).
        const double rs = 0.05;
        var scene = Scene("dust-release.txt", 1000, 0, 0, k, rs, 0.001, 10);
        var s = new double[scene.Model.Dimension];
        var o = scene.Trace(-1.0, 0.0, s);
        Assert.Equal(0, o.Gate);
        double want = (1 - rs * rs) / (4 * k);
        Assert.InRange(o.Time / want, 0.998, 1.002);
    }

    [Theory]
    [InlineData(0.1)]
    [InlineData(0.3)]
    [InlineData(0.45)]
    public void A_released_grain_reaches_the_aphelion_of_the_closed_formula(double beta)
    {
        // From a circular parent orbit: a' = a(1 - b)/(1 - 2b), e' = b/(1 - b), so the aphelion is a/(1 - 2b).
        double apo = 1 / (1 - 2 * beta);
        var p = Params("dust-release.txt", 400, 0, beta, 0, 0.01, 0.001, 100);
        var scene = UserSystemScene.Build(p);
        var path = new ScatterPathRecorder(4, 400_000);
        var o = scene.TracePath(-1.0, 0.0, path);   // away from the (massless) planet at (1, 0)
        Assert.Equal(-1, o.Gate);
        double far = 0;
        for (int i = 0; i < path.Count; i++) far = Math.Max(far, Math.Sqrt(path[i, 0] * path[i, 0] + path[i, 1] * path[i, 1]));
        Assert.Equal(apo, far, apo * 1e-3);
    }

    [Fact]
    public void A_grain_released_from_a_circle_is_lost_from_beta_one_half()
    {
        var s = new double[8];
        Assert.Equal(-1, Scene("dust-release.txt", 2000, 0, 0.49, 0, 0.01, 0.001, 100).Trace(-1, 0, s).Gate);   // aphelion 50
        Assert.Equal(2, Scene("dust-release.txt", 2000, 0, 0.501, 0, 0.01, 0.001, 100).Trace(-1, 0, s).Gate);
    }

    // The Sun-Earth-Moon problem again, written in a frame that does not turn, centred on the Earth and Moon's
    // centre of mass, with the textbook Runge-Kutta 4 step: nothing is shared with the text.
    private static double[] Inertial(double[] rot, double t1, int steps, double phase, bool sun)
    {
        const double mu = 0.0121506683, mS = 328900.541, aS = 388.811143, wS = 0.925195985;
        double[] F(double t, double[] u)
        {
            double ex = -mu * Math.Cos(t), ey = -mu * Math.Sin(t), mx = (1 - mu) * Math.Cos(t), my = (1 - mu) * Math.Sin(t);
            double ang = phase + (1 - wS) * t, gx = aS * Math.Cos(ang), gy = aS * Math.Sin(ang);
            double ax = 0, ay = 0;
            void Pull(double m, double px, double py) { double dx = px - u[0], dy = py - u[1], r = Math.Sqrt(dx * dx + dy * dy); ax += m * dx / (r * r * r); ay += m * dy / (r * r * r); }
            Pull(1 - mu, ex, ey); Pull(mu, mx, my);
            if (sun) { Pull(mS, gx, gy); ax -= mS * gx / (aS * aS * aS); ay -= mS * gy / (aS * aS * aS); }   // the frame falls towards the Sun
            return new[] { u[2], u[3], ax, ay };
        }
        double[] v = { rot[0], rot[1], rot[2] - rot[1], rot[3] + rot[0] };
        double h = t1 / steps;
        static double[] Add(double[] a, double[] b, double k) => a.Zip(b, (x, y) => x + k * y).ToArray();
        for (int i = 0; i < steps; i++)
        {
            double t = i * h;
            var k1 = F(t, v); var k2 = F(t + h / 2, Add(v, k1, h / 2)); var k3 = F(t + h / 2, Add(v, k2, h / 2)); var k4 = F(t + h, Add(v, k3, h));
            for (int d = 0; d < 4; d++) v[d] += h / 6 * (k1[d] + 2 * k2[d] + 2 * k3[d] + k4[d]);
        }
        double c = Math.Cos(t1), sn = Math.Sin(t1), x = c * v[0] + sn * v[1], y = -sn * v[0] + c * v[1];
        return new[] { x, y, c * v[2] + sn * v[3] + y, -sn * v[2] + c * v[3] - x };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sun_Earth_Moon_agrees_with_a_frame_that_does_not_turn(bool sun)
    {
        // Slots: phase (degrees), sun, ratio, span, date.
        const double T = 2.0;   // 9 days: most launches are still on their way out or back
        var scene = Scene("sun-earth-moon.txt", T, 90, sun ? 1 : 0, 1.4, 0, 0);
        int n = 0;
        for (double a = 0.3; a < 6.2; a += 0.6)
        {
            var start = new double[scene.Model.Dimension];
            Assert.True(scene.LaunchState(a, 0, start));
            var s = new double[scene.Model.Dimension];
            var o = scene.Trace(a, 0, s);
            if (o.Gate >= 0) continue;
            var want = Inertial(start[..4], o.Time, 100_000, Math.PI / 2, sun);
            for (int d = 0; d < 4; d++) Assert.Equal(want[d], s[d], 2e-5);
            n++;
        }
        Assert.True(n >= 3, "too few launches were still flying to compare");
    }

    [Fact]
    public void Without_the_Sun_the_Jacobi_constant_is_kept_and_with_it_not()
    {
        double Drift(double sun)
        {
            var scene = Scene("sun-earth-moon.txt", 3, 90, sun, 1.4, 0, 0);
            var a = new double[scene.Model.Dimension]; var b = new double[scene.Model.Dimension];
            Assert.True(scene.LaunchState(1.5, 0, a));
            scene.Trace(1.5, 0, b);
            return Math.Abs(ThreeBodySystem.Jacobi(0.0121506683, b.AsSpan(0, 4)) - ThreeBodySystem.Jacobi(0.0121506683, a.AsSpan(0, 4)));
        }
        Assert.InRange(Drift(0), 0, 1e-6);
        Assert.InRange(Drift(1), 1e-3, 1);
    }

    [Fact]
    public void The_Sun_moves_as_Kepler_says()
        // Not used by the text: the Sun's rate in the turning frame is n_sun - 1, with n_sun^2 a^3 = total mass.
        => Assert.Equal(-0.925195985, Math.Sqrt((328900.541 + 1) / Math.Pow(388.811143, 3)) - 1, 5e-9);

    [Theory]
    [InlineData("dust.txt", 0.0, 0.0, 0.9, 100.0)]
    [InlineData("sun-earth-moon.txt", 3.14159, -1.2, 2.0, 25.0)]
    public void The_fate_boundaries_are_fractal(string file, double cx, double cy, double zoom, double time)
    {
        var p = Params(file, time);
        p.UserSysTolerance = 1e-8;
        const int W = 120, H = 68;
        var c = new UserSystemCalculator(W, H) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = cx, CenterY = cy, Zoom = zoom };
        c.Calculate(TestContext.Current.CancellationToken);
        var stats = BasinMeasures.Measure(c.GateBuffer.Select(g => (int)g).ToArray(), W, H);
        TestContext.Current.TestOutputHelper?.WriteLine(string.Join("\n", stats.Lines()));
        Assert.Equal(3, stats.Categories);
        Assert.InRange(stats.Alpha, 0.0, 0.8);   // a smooth boundary gives 1
    }

    // Single precision is the fast route on a graphics card, double the exact one. Inside a basin a pixel may differ
    // only as often as on the CPU at the looser tolerance that single precision runs (the pass rule of #2049).
    [Theory]
    [InlineData("dust.txt", 0.0, 0.0, 0.9, 25.0, true)]
    [InlineData("dust.txt", 0.0, 0.0, 0.9, 25.0, false)]
    [InlineData("dust-release.txt", 0.0, 0.0, 0.9, 25.0, true)]
    [InlineData("dust-release.txt", 0.0, 0.0, 0.9, 25.0, false)]
    [InlineData("sun-earth-moon.txt", 3.14159, 0.0, 0.7, 12.0, true)]
    [InlineData("sun-earth-moon.txt", 3.14159, 0.0, 0.7, 12.0, false)]
    public void The_Gpu_gives_the_same_fates_when_present(string file, double cx, double cy, double zoom, double time, bool single)
    {
        using var probe = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        if (probe == null) return;
        var beforeD3D = OdeTraceBackends.D3D11Factory;
        var beforeVk = OdeTraceBackends.VulkanFactory;
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = null;
            OdeTraceBackends.VulkanFactory = () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Vulkan;
            int W = single ? 240 : 48, H = single ? 135 : 27;   // double is slow on an old card
            (UserSystemCalculator Calc, double Ms) Render(OdeGpuRoute.Mode mode, double tolerance = 1e-9, bool warm = false)
            {
                UserSystemCalculator.GpuSelection = mode;
                var p = Params(file, time);
                p.UserSysTolerance = tolerance;
                p.UserSysGpuPrecision = single ? BlackHoleGpuPrecision.Single : BlackHoleGpuPrecision.Double;
                var fx = p.Lighting; fx.UseGpuRender = true; p.Lighting = fx;
                var c = new UserSystemCalculator(W, H) { ColorMap = new HsvPalette(), FractalParameters = p, CenterX = cx, CenterY = cy, Zoom = zoom };
                if (warm) c.Calculate(TestContext.Current.CancellationToken);   // the shader build is not timed
                var sw = System.Diagnostics.Stopwatch.StartNew();
                c.Calculate(TestContext.Current.CancellationToken);
                return (c, sw.Elapsed.TotalMilliseconds);
            }
            var (gpu, gpuMs) = Render(OdeGpuRoute.Mode.Gpu, warm: single);
            if (gpu.LastGpuBackend == null) { TestContext.Current.TestOutputHelper?.WriteLine($"{file}: {gpu.LastGpuRoute.Reason}"); return; }   // no fp64 shaders
            var (cpu, cpuMs) = Render(OdeGpuRoute.Mode.Cpu);
            var loose = single ? Render(OdeGpuRoute.Mode.Cpu, OdeTraceBackends.SingleMinRelTol * (1 + 1e-12)).Calc : cpu;
            int interior = 0, inside = 0, edge = 0, floor = 0;
            for (int i = 0; i < W * H; i++)
            {
                bool same = i % W > 0 && i % W < W - 1 && i / W > 0 && i / W < H - 1;
                for (int k = 0; same && k < 9; k++) same = cpu.GateBuffer[i + (k / 3 - 1) * W + k % 3 - 1] == cpu.GateBuffer[i];
                if (same) interior++;
                if (gpu.GateBuffer[i] != cpu.GateBuffer[i]) { if (same) inside++; else edge++; }
                if (same && loose.GateBuffer[i] != cpu.GateBuffer[i]) floor++;
            }
            TestContext.Current.TestOutputHelper?.WriteLine($"{file}: {gpu.LastGpuBackend} {gpuMs:0} ms{(single ? "" : " with the shader build")}, CPU {cpuMs:0} ms; " +
                $"of {W * H} fates {inside} differ inside a basin ({interior} there; CPU floor {floor}), {edge} at a boundary");
            Assert.True(inside <= Math.Max(interior / 10_000, 2 * floor), $"{inside} fates differ inside a basin");
            if (!single) Assert.True(edge <= W * H / 50, $"{edge} fates differ at a boundary");   // chaotic launches
        }
        finally
        {
            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Auto;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = beforeD3D;
            OdeTraceBackends.VulkanFactory = beforeVk;
        }
    }
}
