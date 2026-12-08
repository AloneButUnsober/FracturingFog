// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2197 (hardware-use epic #2195, U1) — live precision of the physics families on the GPU.
// Consumer GPUs run fp64 at a small fraction of their fp32 rate, so Auto measured the double kernel
// slower than a fast CPU and kept every frame there; and the route followed the per-region Lighting
// & FX "GPU render" switch (default off). Now, in the live view, the route follows GPU compute
// (Ctrl+G), a live frame may trace in fp32, and the host then renders one settle frame at the
// family's own precision. Outside the live host (posters, exports, batch, tests) nothing changes.
//
// Independent checks (a fake ODE backend records the precision of every job, so these run without
// a GPU; parity of fp32 against fp64 pixels is S2049's / S2162's, on real backends):
//   • the precision policy table (family precision x live x live precision);
//   • the gate table: host switch in the live view, GPU render outside it, the batch's --gpu off;
//   • each ODE family and the black hole tracer: a live frame runs fp32 and says so ([GPU fp32 live],
//     LastFrameApproximate), the final frame runs the family's precision, live precision Double and
//     a family in Single never mark a frame approximate, Ctrl+G off keeps the CPU;
//   • Live Single overrides an Auto measurement that found the CPU faster; Live Auto respects it;
//   • drag previews use the GPU and their parent reports the child's route;
//   • Auto keeps one measurement per frame size (preview and full frame);
//   • the live host: a live job traces fp32 and is followed by a settle job in double; with live
//     precision Double no job traces fp32; the menu forwards the setting without echo.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Rendering.Lighting;
using FracturingFog.Scattering;
using FracturingFog.ViewState;
using Xunit;

namespace FracturingFog.Server.Tests;

// Installs OdeTraceBackends factories (process-wide): the ODE backend tests' serial collection.
[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2197LivePrecisionTests
{
    private const int W = 48, H = 32;
    private readonly ITestOutputHelper _out;
    public S2197LivePrecisionTests(ITestOutputHelper o) => _out = o;

    // ── Fakes ────────────────────────────────────────────────────────────────────────────────

    /// <summary>An ODE backend that records each job's precision and returns "undecided" outcomes.</summary>
    private sealed class FakeOdeKernel : IOdeTraceKernel
    {
        private readonly List<bool> _singles = new();
        public string Backend => "Fake";
        public string DeviceName => "test device";
        public string LastError => "";
        public bool SupportsDouble => true;
        public bool[] Singles { get { lock (_singles) return _singles.ToArray(); } }
        public OdeResult? Trace(OdeJob job, CancellationToken ct = default)
        {
            lock (_singles) _singles.Add(job.Single);
            var r = new OdeResult(job.Count, job.Family.Dimension, job.Family.Channels);
            Array.Fill(r.Fate, 3);
            return r;
        }
        public void Dispose() { }
    }

    private sealed class FakeBlackHoleKernel : IBlackHoleTraceKernel
    {
        public readonly List<bool> Singles = new();
        public string Backend => "Fake";
        public string DeviceName => "test device";
        public string LastError => "";
        public BlackHoleShadowGpuCalculator.Outcomes? Trace(in BlackHoleGpuParams p, bool single, CancellationToken ct = default)
        {
            Singles.Add(single);
            int n = p.Width * p.Height;
            return new BlackHoleShadowGpuCalculator.Outcomes(new int[n], new double[n * BlackHoleShadowGpuCalculator.DataStride]);
        }
        public void Dispose() { }
    }

    private static T WithFakeOde<T>(Func<FakeOdeKernel, T> body)
    {
        var d3d = OdeTraceBackends.D3D11Factory;
        var vk = OdeTraceBackends.VulkanFactory;
        var fake = new FakeOdeKernel();
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = () => fake;
            OdeTraceBackends.VulkanFactory = null;
            return body(fake);
        }
        finally
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = d3d;
            OdeTraceBackends.VulkanFactory = vk;
        }
    }

    private static void WithFakeOde(Action<FakeOdeKernel> body) => WithFakeOde(f => { body(f); return 0; });

    /// <summary>Run with Hénon-Heiles' (and the shared FF_GPU_ODE) selection forced on this thread.</summary>
    private static void WithSelection(OdeGpuRoute.Mode mode, Action body)
    {
        var hh = HenonHeilesCalculator.GpuSelection;
        var us = UserSystemCalculator.GpuSelection;
        var shared = OdeGpuRoute.Shared;
        HenonHeilesCalculator.GpuSelection = mode;
        UserSystemCalculator.GpuSelection = mode;
        OdeGpuRoute.Shared = mode;
        try { body(); }
        finally
        {
            HenonHeilesCalculator.GpuSelection = hh;
            UserSystemCalculator.GpuSelection = us;
            OdeGpuRoute.Shared = shared;
        }
    }

    private static HenonHeilesCalculator HenonHeiles(Action<FractalParameters>? tweak = null, int w = W, int h = H)
    {
        var p = new FractalParameters();
        tweak?.Invoke(p);
        return new HenonHeilesCalculator(w, h) { FractalParameters = p, ColorMap = new HsvPalette() };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ── Policy and gate ──────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false, false, LivePrecision.Auto, false)]    // a final frame: the family's double
    [InlineData(false, true, LivePrecision.Auto, true)]      // a live frame: fp32
    [InlineData(false, true, LivePrecision.Single, true)]
    [InlineData(false, true, LivePrecision.Double, false)]   // live precision Double: as before #2197
    [InlineData(true, false, LivePrecision.Double, true)]    // a family in Single is fp32 everywhere
    [InlineData(true, true, LivePrecision.Double, true)]
    public void The_Precision_Policy(bool familySingle, bool live, LivePrecision precision, bool single)
        => Assert.Equal(single, OdeGpuFrame.RunSingle(familySingle, live, precision));

    [Theory]
    [InlineData(null, false, true, "none")]      // outside the live host, GPU render off: nothing asked (unchanged)
    [InlineData(null, true, true, "gpu")]        // outside the live host, GPU render on (unchanged)
    [InlineData(null, true, false, "off")]       // ... but --gpu off keeps the CPU
    [InlineData(true, false, true, "gpu")]       // the live view with Ctrl+G on: GPU render not needed
    [InlineData(false, true, true, "off")]       // Ctrl+G off wins over GPU render
    [InlineData(true, true, false, "off")]       // --gpu off wins everywhere
    public void The_Gate(bool? hostAllowed, bool gpuRender, bool processAllowed, string expected)
    {
        var fx = LightingFxData.CreateDefault();
        fx.UseGpuRender = gpuRender;
        var gate = OdeGpuRoute.Gate(hostAllowed, in fx, processAllowed);
        switch (expected)
        {
            case "gpu": Assert.Null(gate); break;
            case "none": Assert.Equal(GpuRouteState.NotRequested, gate!.Value.State); break;
            default:
                Assert.Equal(GpuRouteState.CpuFallback, gate!.Value.State);
                Assert.Equal("[CPU: GPU compute off]", gate.Value.StatusTag);
                break;
        }
    }

    // ── Calculators ──────────────────────────────────────────────────────────────────────────

    [Fact]
    public void A_Live_Frame_Traces_Fp32_And_The_Final_Frame_The_Familys_Double()
    {
        WithFakeOde(fake => WithSelection(OdeGpuRoute.Mode.Gpu, () =>
        {
            var c = HenonHeiles();
            c.GpuComputeAllowed = true;   // the live host with Ctrl+G on (GPU render stays off)
            c.LiveFrame = true;
            c.Calculate(Ct);
            Assert.True(c.LastFrameApproximate);
            Assert.Equal("[GPU fp32 live: test device]", c.LastGpuRoute.StatusTag);
            Assert.Contains("settles to fp64", c.LastGpuRoute.Detail);
            Assert.Contains("fp32 live", c.LastGpuBackend);

            c.LiveFrame = false;          // the settle frame
            c.Calculate(Ct);
            Assert.False(c.LastFrameApproximate);
            Assert.Equal("[GPU: test device]", c.LastGpuRoute.StatusTag);

            c.LiveFrame = true;           // live precision Double: no fp32, nothing to settle
            c.LivePrecision = LivePrecision.Double;
            c.Calculate(Ct);
            Assert.False(c.LastFrameApproximate);

            Assert.Equal(new[] { true, false, false }, fake.Singles);
        }));
    }

    [Fact]
    public void A_Family_In_Single_Is_Never_Approximate()
    {
        WithFakeOde(fake => WithSelection(OdeGpuRoute.Mode.Gpu, () =>
        {
            var c = HenonHeiles(p => p.HenonHeilesGpuPrecision = BlackHoleGpuPrecision.Single);
            c.GpuComputeAllowed = true;
            c.LiveFrame = true;
            c.Calculate(Ct);
            Assert.False(c.LastFrameApproximate);
            Assert.Equal("[GPU fp32: test device]", c.LastGpuRoute.StatusTag);
            c.LiveFrame = false;
            c.Calculate(Ct);
            Assert.Equal(new[] { true, true }, fake.Singles);
        }));
    }

    [Fact]
    public void Ctrl_G_Off_Keeps_The_Cpu_And_Outside_The_Host_Gpu_Render_Still_Decides()
    {
        WithFakeOde(fake => WithSelection(OdeGpuRoute.Mode.Gpu, () =>
        {
            var off = HenonHeiles();
            off.GpuComputeAllowed = false;
            off.LiveFrame = true;
            off.Calculate(Ct);
            Assert.Equal("[CPU: GPU compute off]", off.LastGpuRoute.StatusTag);
            Assert.False(off.LastFrameApproximate);

            var poster = HenonHeiles();   // outside the host, GPU render off (the default)
            poster.Calculate(Ct);
            Assert.Equal(GpuRouteState.NotRequested, poster.LastGpuRoute.State);
            Assert.Empty(fake.Singles);

            var cpu = HenonHeiles();
            cpu.Calculate(Ct);
            Assert.Equal(cpu.ColorBuffer, off.ColorBuffer);   // both traced on the CPU
        }));
    }

    [Fact]
    public void Live_Single_Overrides_A_Cpu_Faster_Measurement_And_Live_Auto_Respects_It()
    {
        WithFakeOde(fake => WithSelection(OdeGpuRoute.Mode.Auto, () =>
        {
            OdeGpuRoute.Record(fake, HenonHeilesGpu.Family.Key, single: true, new OdeGpuRoute.Measurement(1.0, 100.0, W * H));
            var c = HenonHeiles();
            c.GpuComputeAllowed = true;
            c.LiveFrame = true;
            c.Calculate(Ct);
            Assert.Equal("[CPU: CPU faster]", c.LastGpuRoute.StatusTag);
            Assert.False(c.LastFrameApproximate);
            Assert.Empty(fake.Singles);

            c.LivePrecision = LivePrecision.Single;
            c.Calculate(Ct);
            Assert.Equal("[GPU fp32 live: test device]", c.LastGpuRoute.StatusTag);
            Assert.True(c.LastFrameApproximate);
            Assert.Equal(new[] { true }, fake.Singles);
        }));
    }

    [Fact]
    public void Drag_Previews_Use_The_Gpu_And_The_Parent_Reports_Their_Route()
    {
        WithFakeOde(fake => WithSelection(OdeGpuRoute.Mode.Gpu, () =>
        {
            var c = HenonHeiles(w: 2 * W, h: 2 * H);
            c.GpuComputeAllowed = true;
            c.LiveFrame = true;
            c.LowResPreview = true;
            c.LowResPreviewScaleOverride = 0.5;
            c.Calculate(Ct);
            Assert.Equal("[GPU fp32 live: test device]", c.LastGpuRoute.StatusTag);
            Assert.True(c.LastFrameApproximate);
            Assert.Equal(new[] { true }, fake.Singles);
        }));
    }

    [Fact]
    public void Every_Ode_Family_Runs_Live_Frames_In_Fp32_And_Final_Frames_In_Its_Precision()
    {
        WithFakeOde(fake => WithSelection(OdeGpuRoute.Mode.Gpu, () =>
        {
            void Check(string name, IFractalCalculator calc, bool finalOnGpu)
            {
                var lf = (ILiveFrameCalculator)calc;
                var route = (IGpuRouteSource)calc;
                int before = fake.Singles.Length;
                lf.GpuComputeAllowed = true;
                lf.LiveFrame = true;
                calc.Calculate(Ct);
                Assert.True(lf.LastFrameApproximate, name);
                Assert.Equal("[GPU fp32 live: test device]", route.LastGpuRoute.StatusTag);
                lf.LiveFrame = false;
                calc.Calculate(Ct);
                Assert.False(lf.LastFrameApproximate, name);
                var jobs = fake.Singles.Skip(before).ToArray();
                Assert.Equal(finalOnGpu ? new[] { true, false } : new[] { true }, jobs);
                _out.WriteLine($"{name}: live {route.LastGpuRoute.StatusTag ?? "(none)"} after; jobs {string.Join(",", jobs)}");
            }

            Check("three-body", new ThreeBodyCalculator(W, H) { FractalParameters = new FractalParameters(), ColorMap = new HsvPalette() }, true);
            Check("spinning binaries", new SpinningBinaryCalculator(W, H) { FractalParameters = new FractalParameters(), ColorMap = new HsvPalette() }, true);

            // User System: fp32 only on the GPU until #2163, so with precision Double the final frame
            // traces on the CPU (and says why), while live frames use fp32.
            var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == "User System - Driven Pendulum");
            var up = new FractalParameters();
            region.Params!.ApplyTo(up);
            var us = new UserSystemCalculator(W, H)
            {
                FractalParameters = up, ColorMap = new HsvPalette(), CenterX = region.CenterX, CenterY = region.CenterY, Zoom = region.Zoom,
            };
            Check("user system", us, finalOnGpu: false);
            Assert.Equal("[CPU: fp64 not on GPU yet]", us.LastGpuRoute.StatusTag);
        }));
    }

    [Fact]
    public void The_Black_Hole_Tracer_Follows_The_Same_Rule()
    {
        var beforeFactory = BlackHoleTraceBackends.D3D11Factory;
        var beforeSel = BlackHoleTraceBackends.Selection;
        var beforeGpu = BlackHoleShadowCalculator.GpuSelection;
        var fake = new FakeBlackHoleKernel();
        try
        {
            BlackHoleTraceBackends.ResetForTests();
            BlackHoleTraceBackends.D3D11Factory = () => fake;
            BlackHoleTraceBackends.Selection = BlackHoleTraceBackends.Choice.D3D11;
            BlackHoleShadowCalculator.GpuSelection = BlackHoleShadowCalculator.GpuBlackHoleMode.Gpu;
            var c = new BlackHoleShadowCalculator(W, H) { FractalParameters = new FractalParameters(), ColorMap = new HsvPalette() };

            c.Calculate(Ct);   // outside the host, GPU render off: unchanged
            Assert.Equal(GpuRouteState.NotRequested, c.LastGpuRoute.State);

            c.GpuComputeAllowed = true;
            c.LiveFrame = true;
            c.Calculate(Ct);
            Assert.True(c.LastFrameApproximate);
            Assert.Equal("[GPU fp32 live: test device]", c.LastGpuRoute.StatusTag);
            Assert.Contains("fp32 live", c.LastPrecisionLabel);

            c.LiveFrame = false;
            c.Calculate(Ct);
            Assert.False(c.LastFrameApproximate);
            Assert.Equal("[GPU: test device]", c.LastGpuRoute.StatusTag);

            c.GpuComputeAllowed = false;
            c.LiveFrame = true;
            c.Calculate(Ct);
            Assert.Equal("[CPU: GPU compute off]", c.LastGpuRoute.StatusTag);

            Assert.Equal(new[] { true, false }, fake.Singles);
        }
        finally
        {
            BlackHoleShadowCalculator.GpuSelection = beforeGpu;
            BlackHoleTraceBackends.Selection = beforeSel;
            BlackHoleTraceBackends.ResetForTests();
            BlackHoleTraceBackends.D3D11Factory = beforeFactory;
        }
    }

    [Fact]
    public void Auto_Keeps_One_Measurement_Per_Frame_Size()
    {
        var kernel = new object();
        var full = new OdeGpuRoute.Measurement(10, 1, 640 * 480);
        var preview = new OdeGpuRoute.Measurement(10, 20, 160 * 120);   // a 1/4-scale preview: 1/16 the pixels
        OdeGpuRoute.Record(kernel, "fam", true, full);
        OdeGpuRoute.Record(kernel, "fam", true, preview);
        Assert.Same(full, OdeGpuRoute.Known(kernel, "fam", true, 640 * 480));
        Assert.Same(preview, OdeGpuRoute.Known(kernel, "fam", true, 160 * 120));
        Assert.Null(OdeGpuRoute.Known(kernel, "fam", false, 640 * 480));   // per precision

        var again = new OdeGpuRoute.Measurement(9, 1, 600 * 480);          // the same size again replaces it
        OdeGpuRoute.Record(kernel, "fam", true, again);
        Assert.Same(again, OdeGpuRoute.Known(kernel, "fam", true, 640 * 480));
        Assert.Same(preview, OdeGpuRoute.Known(kernel, "fam", true, 160 * 120));

        for (int i = 1; i <= OdeGpuRoute.MaxSizesKept; i++)                  // past the cap the oldest goes
            OdeGpuRoute.Record(kernel, "fam", true, new OdeGpuRoute.Measurement(1, 1, (1 << (20 + 3 * i))));
        Assert.Null(OdeGpuRoute.Known(kernel, "fam", true, 160 * 120));
    }

    // ── The live host ────────────────────────────────────────────────────────────────────────

    private sealed class NullRenderer : IFractalRenderer
    {
        public void UpdateTexture(uint[] colorBuffer, int width, int height) { }
        public void Render() { }
        public void Resize(int width, int height) { }
        public string RendererDescription => "null";
        public bool VSync { get; set; }
        public void Dispose() { }
    }

    /// <summary>A Mandelbrot compute kernel stub, so the host's GPU compute switch can be on.</summary>
    private sealed class StubKernel : IGpuKernel
    {
        public bool HasGpuPalette => false;
        public double LastDispatchMs => 0;
        public double LastReadbackMs => 0;
        public string BackendLabel => "Stub";
        public void SetPalette(FracturingFog.Interefaces.IGpuHlslPalette? palette) { }
        public void Run(int width, int height, double centerX, double centerY, double scale, int maxIter,
            double bailout2, int[] iterDst, float[] smoothDst, float[] finalZrDst, float[] finalZiDst,
            float[] finalDrDst, float[] finalDiDst, int[]? perRowMaxIter = null,
            FractalKind kind = FractalKind.Mandelbrot, float param0 = 0f, float param1 = 0f, uint[]? colorDst = null,
            float[]? trapDst = null, GpuDomainWarp warp = default)
            => Array.Fill(iterDst, maxIter, 0, width * height);
        public void Dispose() { }
    }

    private static FractalRenderHost Host(LivePrecision precision, out SemaphoreSlim frames)
    {
        var state = new FractalViewState { FractalType = FractalType.HenonHeilesBasins, FractalParameters = new FractalParameters() };
        var host = new FractalRenderHost(new NullRenderer(), state, W, H, ColorPalette.BuiltIns[0])
        {
            GpuKernelFactory = (_, _) => new StubKernel(),
            LivePhysicsPrecision = precision,
        };
        host.UseGpuCompute = true;
        var sem = new SemaphoreSlim(0);
        host.FrameCompleted += (_, _) => sem.Release();
        frames = sem;
        return host;
    }

    [Fact]
    public void The_Live_Host_Settles_An_Fp32_Frame_In_Double()
    {
        WithFakeOde(fake =>
        {
            using var host = Host(LivePrecision.Auto, out var frames);
            Assert.True(host.UseGpuCompute);
            host.Trigger();
            var deadline = DateTime.UtcNow.AddSeconds(60);
            bool settled = false;
            while (!settled && DateTime.UtcNow < deadline)
            {
                frames.Wait(TimeSpan.FromMilliseconds(250));
                var s = fake.Singles;
                int firstLive = Array.IndexOf(s, true);
                settled = firstLive >= 0 && Array.IndexOf(s, false, firstLive) > firstLive;
            }
            _out.WriteLine("jobs: " + string.Join(",", fake.Singles));
            Assert.True(settled, "no fp32 live job followed by a double settle job: " + string.Join(",", fake.Singles));
            Assert.False(fake.Singles[^1]);   // the view ends on the family's precision
        });
    }

    [Fact]
    public void With_Live_Precision_Double_The_Host_Never_Traces_Fp32()
    {
        WithFakeOde(fake =>
        {
            using var host = Host(LivePrecision.Double, out var frames);
            host.Trigger();
            Assert.True(frames.Wait(TimeSpan.FromSeconds(60)), "no frame");
            frames.Wait(TimeSpan.FromSeconds(1));   // any follow-on job
            _out.WriteLine("jobs: " + string.Join(",", fake.Singles));
            Assert.NotEmpty(fake.Singles);
            Assert.All(fake.Singles, s => Assert.False(s));
        });
    }

    [Fact]
    public void The_Setting_Defaults_Auto_And_The_Menu_Forwards_It()
    {
        using var host = new FractalRenderHost(new NullRenderer(), new FractalViewState(), W, H, ColorPalette.BuiltIns[0]);
        Assert.Equal(LivePrecision.Auto, host.LivePhysicsPrecision);
        var vm = new FracturingFog.UI.Avalonia.ViewModels.FloatingMenuViewModel();
        LivePrecision? got = null;
        vm.LivePhysicsPrecisionChanged += (_, v) => got = v;
        vm.SetLivePhysicsPrecisionState(LivePrecision.Single);
        Assert.Equal((int)LivePrecision.Single, vm.LivePhysicsPrecisionIndex);
        Assert.Null(got);   // seeding does not echo back
        vm.LivePhysicsPrecisionIndex = (int)LivePrecision.Double;
        Assert.Equal(LivePrecision.Double, got);
        Assert.Equal(3, vm.LivePhysicsPrecisionChoices.Count);
    }
}
