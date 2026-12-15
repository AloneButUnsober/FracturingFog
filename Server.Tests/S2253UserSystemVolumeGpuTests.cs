// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2253 — GPU routes for the User System Volume: the grid trace on the GPU ODE route and the fate
// raymarch kernel.
//
// Independent checks (issue done-when):
//  - Trace parity: GPU fp32 fates against the CPU (fp64) on a fixed volume. As the 2D route's test
//    (S2162): cells whose 3 x 3 x 3 neighbourhood has one CPU fate are interior; the GPU may differ on
//    at most max(1 in 10,000, twice the CPU's own floor) of them, the floor being how many interior
//    cells the CPU itself changes at the fp32 kernel's tolerance or at a tolerance x (1 + 1e-12). The
//    rest of the differences must sit on the basin boundaries, within the stated share of boundary
//    cells (BoundaryShare).
//  - Raymarch parity: GPU against the CPU reference raymarch per pixel: at most 0.5 % of pixels with
//    a channel more than 2 units off (the Cosmic Web volume's rule, #2024), and the depth within two
//    march steps where the CPU has one.
// Vulkan runs here (DXC); D3D11 (FXC) on hardware and WARP is checked by --usvolprobe (the test project
// is net10.0 and does not reference Rendering.D3D), which also measures the cost.
//  - Routing: the gate, the CPU choice, no device, a system without a GPU form, fp64, the route tags of
//    both stages, and the cache rule (an fp32 live grid never serves a final frame).

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using FracturingFog;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Cli;
using FracturingFog.CosmicWeb;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2253UserSystemVolumeGpuTests
{
    private readonly ITestOutputHelper _out;
    public S2253UserSystemVolumeGpuTests(ITestOutputHelper o) => _out = o;

    /// <summary>The stated share of boundary cells the GPU fp32 trace may change (the rest must agree).</summary>
    public const double BoundaryShare = 0.05;
    /// <summary>The raymarch rule: pixels with a channel more than <see cref="ChannelTolerance"/> off, at most this share.</summary>
    public const double MaxOffPixels = 0.005;
    public const int ChannelTolerance = 2;

    private const string Preset = "User System Volume - Duffing over Damping";

    private static FractalParameters PresetParams(int grid, out FractalRegion region)
    {
        region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == Preset);
        var p = new FractalParameters();
        region.Params!.ApplyTo(p);
        p.UserSysVolumeGrid = grid;
        return p;
    }

    /// <summary>The live host's switches, for a frame outside a calculator.</summary>
    private sealed class Frame : ILiveFrameCalculator
    {
        public bool LiveFrame { get; set; }
        public LivePrecision LivePrecision { get; set; } = LivePrecision.Auto;
        public bool LastFrameApproximate => false;
        public bool? GpuComputeAllowed { get; set; } = true;
    }

    private static int Code(sbyte f) => f;

    private static Func<IOdeTraceKernel?>? s_d3d, s_vk;

    private static void UseVulkanOde()
    {
        s_d3d = OdeTraceBackends.D3D11Factory; s_vk = OdeTraceBackends.VulkanFactory;
        OdeTraceBackends.ResetForTests();
        OdeTraceBackends.D3D11Factory = null;
        OdeTraceBackends.VulkanFactory = () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
        OdeTraceBackends.Selection = OdeTraceBackends.Choice.Vulkan;
        UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
    }

    private static void RestoreOde()
    {
        UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;
        OdeTraceBackends.Selection = OdeTraceBackends.Choice.Auto;
        OdeTraceBackends.ResetForTests();
        OdeTraceBackends.D3D11Factory = s_d3d;
        OdeTraceBackends.VulkanFactory = s_vk;
    }

    /// <summary>Cells whose 3 x 3 x 3 neighbourhood (inside the grid) has one CPU outcome.</summary>
    private static bool[] Interior(sbyte[] f, int g)
    {
        var inn = new bool[f.Length];
        System.Threading.Tasks.Parallel.For(0, g, k =>
        {
            for (int j = 0; j < g; j++)
                for (int i = 0; i < g; i++)
                {
                    int idx = (k * g + j) * g + i;
                    bool same = true;
                    for (int dk = -1; dk <= 1 && same; dk++)
                        for (int dj = -1; dj <= 1 && same; dj++)
                            for (int di = -1; di <= 1 && same; di++)
                            {
                                int ii = i + di, jj = j + dj, kk = k + dk;
                                if (ii < 0 || jj < 0 || kk < 0 || ii >= g || jj >= g || kk >= g) continue;
                                if (f[(kk * g + jj) * g + ii] != f[idx]) same = false;
                            }
                    inn[idx] = same;
                }
        });
        return inn;
    }

    // ── Trace parity (Vulkan, fp32 vs CPU fp64) ──

    [Theory]
    [InlineData("launch volume", 32)]
    [InlineData("param slices", 24)]
    public void Gpu_Fp32_Trace_Meets_The_Pass_Rule_On_A_Fixed_Volume_When_Present(string kind, int g)
    {
        using (var probe = FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext())
            if (probe == null) return;   // no Vulkan device
        FractalParameters Make()
        {
            var p = PresetParams(g, out _);
            if (kind == "param slices")
            {
                // Two launch variables, the damping a param: the third axis sets param 0 per slice.
                p.UserSysText = "state x v\nparam delta = 0.3 [0, 1]\nx' = v\nv' = -delta*v + x - x^3\n" +
                                "exit if (x + 1)^2 + v^2 < 0.0025\nexit if (x - 1)^2 + v^2 < 0.0025";
                p.SetUserSysSlot(0, 0.3);
            }
            p.UserSysGpuPrecision = BlackHoleGpuPrecision.Single;
            return p;
        }
        var p0 = Make();
        var box = UserSystemLaunchBox.Of(p0);
        var ct = TestContext.Current.CancellationToken;
        var cpu = UserSystemFateVolume.Build(p0, box, g, ct);
        var pTol = Make(); pTol.UserSysTolerance = Math.Max(pTol.UserSysTolerance, OdeTraceBackends.SingleMinRelTol) * (1.0 + 1e-12);
        var cpuTol = UserSystemFateVolume.Build(pTol, box, g, ct);
        var pSelf = Make(); pSelf.UserSysTolerance *= 1.0 + 1e-12;
        var cpuSelf = UserSystemFateVolume.Build(pSelf, box, g, ct);
        try
        {
            UseVulkanOde();
            var gpu = UserSystemFateVolume.Build(Make(), box, g, new Frame(), ct);
            Assert.True(gpu.Backend != null, $"not on the GPU: {gpu.Route.Reason} {gpu.Route.Detail}");
            Assert.StartsWith("Vulkan", gpu.Backend);
            Assert.Equal(GpuRouteState.Gpu, gpu.Route.State);
            Assert.False(gpu.Approximate);   // GPU precision Single: the family's own precision
            Assert.Equal(kind == "param slices" ? UserSystemFateVolume.DepthAxis.FirstParam : UserSystemFateVolume.DepthAxis.LaunchVariable, gpu.Depth);

            var inn = Interior(cpu.Fates, g);
            int interior = 0, boundary = 0, gpuIn = 0, gpuEdge = 0, floorTol = 0, floorSelf = 0;
            for (int i = 0; i < cpu.Fates.Length; i++)
            {
                bool differ = gpu.Fates[i] != cpu.Fates[i];
                if (inn[i]) { interior++; if (differ) gpuIn++; if (cpuTol.Fates[i] != cpu.Fates[i]) floorTol++; if (cpuSelf.Fates[i] != cpu.Fates[i]) floorSelf++; }
                else { boundary++; if (differ) gpuEdge++; }
            }
            int allowed = Math.Max(interior / 10_000, 2 * Math.Max(floorTol, floorSelf));
            // The GPU really traced the volume: its fp32 exit times differ from the CPU's fp64 ones in most
            // cells (bit-equal times everywhere would mean the CPU traced them).
            int timesDiffer = 0;
            for (int i = 0; i < cpu.Times.Length; i++) if (gpu.Times[i] != cpu.Times[i]) timesDiffer++;
            _out.WriteLine($"exit times differ from the CPU's in {timesDiffer} of {cpu.Times.Length} cells");
            Assert.True(timesDiffer > cpu.Times.Length / 2, $"only {timesDiffer} cells' times differ: the GPU did not trace the volume");
            _out.WriteLine($"{kind} {g}^3: {interior} interior, {boundary} boundary; GPU fp32 differs {gpuIn} interior / {gpuEdge} boundary " +
                           $"({(double)gpuEdge / Math.Max(1, boundary):P2}); CPU floor {floorTol} (fp32 tolerance) / {floorSelf} (x(1+1e-12)); allowed {allowed}");
            Assert.True(interior > 1000 && boundary > 100, $"{interior} interior / {boundary} boundary: not a useful volume");
            Assert.True(gpuIn <= allowed, $"{gpuIn} interior cells differ (allowed {allowed})");
            Assert.True(gpuEdge <= BoundaryShare * boundary, $"{gpuEdge} of {boundary} boundary cells differ (allowed {BoundaryShare:P0})");
            Assert.Equal(cpu.FateCells.Sum(), cpu.FateCells.Sum());
        }
        finally { RestoreOde(); }
    }

    // ── Raymarch parity (Vulkan vs the CPU reference) ──

    [Theory]
    [InlineData(UserSystemVolumeShow.Boundaries)]
    [InlineData(UserSystemVolumeShow.Fates)]
    public void Gpu_Raymarch_Matches_The_Cpu_Reference_When_Present(UserSystemVolumeShow show)
    {
        using var k = FracturingFog.Rendering.Vulkan.UserSystemVolumeVulkanKernel.TryCreateWithOwnContext();
        if (k == null) return;   // no Vulkan device
        var p = PresetParams(32, out var region);
        p.UserSysVolumeShow = show;
        var grid = UserSystemVolumeCalculator.GridFor(p, TestContext.Current.CancellationToken);
        Assert.Null(grid.Error);
        var map = new HsvPalette();
        var colours = grid.Colours(UserSystemCalculator.ColourFn(map, 256, UserSystemScene.Build(p)));
        var cover = UserSystemFateVolume.Coverage(grid, p.UserSysVolumeShow, p.UserSysVolumeFate);
        var field = UserSystemVolumeCalculator.FieldFor(grid.Grid, colours, cover);
        Assert.NotNull(field);
        var (r, gr, b) = UserSystemFateVolume.Premultiplied(colours, cover);
        foreach (var (theta, phi, zoom) in new[] { (0.6, 1.1, region.Zoom), (2.4, 0.5, 1.6), (-1.0, 2.0, 0.8) })
        {
            p.UserSysVolumeCameraTheta = theta; p.UserSysVolumeCameraPhi = phi;
            var cam = UserSystemVolumeCalculator.CameraFor(p, zoom, 160, 100);
            var vp = UserSystemVolumeCalculator.ParamsFor(p, cam, grid.Grid, 0xFF101820u);
            var cpu = UserSystemFateVolume.Render(vp, cover, r, gr, b);
            var gpu = k.Render(vp, field!, TestContext.Current.CancellationToken);
            Assert.True(gpu != null, k.LastError);
            int off = 0, maxd = 0, depthOff = 0, hits = 0;
            for (int i = 0; i < cpu.Colour.Length; i++)
            {
                int d = 0;
                for (int s = 0; s < 24; s += 8) d = Math.Max(d, Math.Abs((int)((cpu.Colour[i] >> s) & 0xFF) - (int)((gpu!.Colour[i] >> s) & 0xFF)));
                maxd = Math.Max(maxd, d);
                if (d > ChannelTolerance) off++;
                if (float.IsFinite(cpu.Depth[i]))
                {
                    hits++;
                    if (!(Math.Abs(gpu!.Depth[i] - cpu.Depth[i]) <= 2 * vp.Ds)) depthOff++;
                }
            }
            _out.WriteLine($"{show} theta {theta} phi {phi}: {off} px >{ChannelTolerance} off, max {maxd}; {hits} hits, {depthOff} depth more than 2 steps off");
            Assert.True(hits > 500, $"{hits} pixels hit the volume");
            Assert.True(off <= MaxOffPixels * cpu.Colour.Length, $"{off} pixels more than {ChannelTolerance} units off");
            Assert.True(depthOff <= MaxOffPixels * cpu.Colour.Length, $"{depthOff} pixels' depth more than two steps off");
        }
    }

    [Fact]
    public void The_Kernel_Source_Keeps_The_Cpu_Constants()
    {
        Assert.Equal(UserSystemFateVolume.Ambient, FracturingFog.Rendering.UserSystemVolumeKernelSource.Ambient);
        string src = FracturingFog.Rendering.UserSystemVolumeKernelSource.Source;
        Assert.Contains("0.3f + (1.0f - 0.3f) *", src);
        Assert.Contains("if (v <= 1e-4f) continue;", src);
        Assert.Contains("T < 1.0f / 512.0f", src);   // VolumeRaymarch.StopTransmittance
        Assert.Contains("T < 0.5f", src);            // VolumeRaymarch.DepthTransmittance
        Assert.Equal(1f / 512f, VolumeRaymarch.StopTransmittance);
        Assert.Equal(0.5f, VolumeRaymarch.DepthTransmittance);
    }

    // ── Band order and steering (TDR budget) ──

    [Theory]
    [InlineData(960, 600)]
    [InlineData(7, 13)]
    [InlineData(1, 1)]
    [InlineData(1921, 1081)]
    [InlineData(3840, 2160)]
    public void The_Tile_Order_Marches_Every_Pixel_Once(int w, int h)
    {
        int pixels = w * h;
        int tiles = FracturingFog.Rendering.UserSystemVolumeKernelSource.Tiles(pixels);
        uint stride = FracturingFog.Rendering.UserSystemVolumeKernelSource.TileStride(tiles);
        Assert.True(stride == 1 || (stride < tiles && tiles % stride != 0));
        var seen = new bool[pixels];
        int hits = 0;
        for (long t = 0; t < (long)tiles * FracturingFog.Rendering.UserSystemVolumeKernelSource.GroupSize; t++)
        {
            long idx = FracturingFog.Rendering.UserSystemVolumeKernelSource.PixelOf(t, pixels, stride);
            if (idx < 0) continue;
            Assert.False(seen[idx], $"pixel {idx} twice");
            seen[idx] = true;
            hits++;
        }
        Assert.Equal(pixels, hits);
    }

    [Fact]
    public void A_First_Band_Is_Spread_Over_The_Whole_Frame()
    {
        const int w = 960, h = 600;
        int tiles = FracturingFog.Rendering.UserSystemVolumeKernelSource.Tiles(w * h);
        uint stride = FracturingFog.Rendering.UserSystemVolumeKernelSource.TileStride(tiles);
        var rows = new HashSet<long>();
        for (long t = 0; t < 4096; t++) rows.Add(FracturingFog.Rendering.UserSystemVolumeKernelSource.PixelOf(t, w * h, stride) / w);
        // 64 tiles of one row each: spread so that every tenth of the frame's height has some.
        var tenths = rows.Select(r => r * 10 / h).Distinct().Count();
        _out.WriteLine($"first band: {rows.Count} rows, {tenths} tenths of the height");
        Assert.Equal(10, tenths);
    }

    /// <summary>Simulated band times for a 4K frame at a GT 710-like cost: rows of sky (0.00002 ms a pixel) above
    /// and below a band of volume (0.0006 ms a pixel, 40 % of the rows), three frames on one kernel.</summary>
    private static double LongestBand(int w, int h, uint stride, out int bands)
    {
        int pixels = w * h, threads = FracturingFog.Rendering.UserSystemVolumeKernelSource.Tiles(pixels) * 64;
        double Rate(long idx) { long row = idx / w; return row >= 0.3 * h && row < 0.7 * h ? 6e-4 : 2e-5; }
        int band = 4096;
        double longest = 0;
        bands = 0;
        for (int frame = 0; frame < 3; frame++)
            for (int start = 0; start < threads;)
            {
                int end = Math.Min(threads, start + band);
                double ms = 0;
                for (long t = start; t < end; t++)
                {
                    long idx = FracturingFog.Rendering.UserSystemVolumeKernelSource.PixelOf(t, pixels, stride);
                    if (idx >= 0) ms += Rate(idx);
                }
                longest = Math.Max(longest, ms);
                bands++;
                band = FracturingFog.Rendering.UserSystemVolumeKernelSource.NextBand(end - start, ms, 100);
                start = end;
            }
        return longest;
    }

    [Fact]
    public void Steering_Keeps_Every_Band_Near_The_Target_On_A_Slow_Card_At_4K()
    {
        const int w = 3840, h = 2160;
        uint stride = FracturingFog.Rendering.UserSystemVolumeKernelSource.TileStride(FracturingFog.Rendering.UserSystemVolumeKernelSource.Tiles(w * h));
        double interleaved = LongestBand(w, h, stride, out int n1);
        double rowOrder = LongestBand(w, h, 1, out int n2);
        _out.WriteLine($"4K, 3 frames: tile order longest band {interleaved:0} ms ({n1} bands); row order {rowOrder:0} ms ({n2} bands)");
        Assert.True(interleaved <= 150, $"longest band {interleaved:0} ms (target 100)");
        // Row order (the old layout): cheap sky rows grow the band before it meets the volume.
        Assert.True(rowOrder > 1000, $"row order's longest band {rowOrder:0} ms: the simulation no longer shows the hazard");
    }

    [Fact]
    public void The_Next_Band_Scales_The_Band_That_Ran()
    {
        // A short last band of a frame (640 threads in 1 ms) asks for 4x that band, not 4x a nominal size.
        Assert.Equal(2560, FracturingFog.Rendering.UserSystemVolumeKernelSource.NextBand(640, 1, 100));
        Assert.Equal(64_000, FracturingFog.Rendering.UserSystemVolumeKernelSource.NextBand(128_000, 200, 100));
        Assert.Equal(0, FracturingFog.Rendering.UserSystemVolumeKernelSource.NextBand(100_000, 50, 100) % 64);
        Assert.Equal(FracturingFog.Rendering.UserSystemVolumeKernelSource.MaxBandPixels,
                     FracturingFog.Rendering.UserSystemVolumeKernelSource.NextBand(4_000_000, 1, 100));
        Assert.Equal(256, FracturingFog.Rendering.UserSystemVolumeKernelSource.NextBand(64, 1000, 100));
    }

    [Fact]
    public void Cells_Pack_Coverage_And_Colour_And_Refuse_A_Fractional_Coverage()
    {
        var colours = new uint[] { 0xFF123456, 0xFFABCDEF, 0xFF000000, 0xFF0000FF };
        var cells = UserSystemVolumeField.PackCells(colours, new[] { 1f, 0f, 1f, 0f })!;
        Assert.Equal(new uint[] { 0x01123456, 0, 0x01000000, 0 }, cells);   // a black drawn cell keeps its flag
        Assert.Null(UserSystemVolumeField.PackCells(colours, new[] { 1f, 0.5f, 0f, 0f }));
        // The cache: the same cells reuse the field (the kernel keeps its upload); other cells do not.
        int g = 16;
        var c = Enumerable.Repeat(0xFF808080u, g * g * g).ToArray();
        var cov = new float[g * g * g]; for (int i = 0; i < cov.Length; i += 3) cov[i] = 1f;
        var f1 = UserSystemVolumeCalculator.FieldFor(g, c, cov);
        var f2 = UserSystemVolumeCalculator.FieldFor(g, (uint[])c.Clone(), (float[])cov.Clone());
        Assert.Same(f1, f2);
        cov[1] = 1f;
        Assert.NotSame(f1, UserSystemVolumeCalculator.FieldFor(g, c, cov));
    }

    // ── Routing ──

    private sealed class FakeOdeKernel : IOdeTraceKernel
    {
        public int Traces;
        public string Backend => "Fake";
        public string DeviceName => "test device";
        public string LastError => "";
        public bool SupportsDouble => true;
        public OdeResult? Trace(OdeJob job, CancellationToken ct = default)
        {
            Interlocked.Increment(ref Traces);
            var r = new OdeResult(job.Count, job.Family.Dimension, job.Family.Channels);
            Array.Fill(r.Fate, 2);   // every traced cell "escaped" with fate 1
            Array.Fill(r.Body, 1);
            return r;
        }
        public void Dispose() { }
    }

    private static UserSystemVolumeCalculator Calc(FractalParameters p, bool? gpu, bool live = false)
        => new(48, 32) { ColorMap = new HsvPalette(), FractalParameters = p, GpuComputeAllowed = gpu, LiveFrame = live };

    [Fact]
    public void The_Trace_Route_Follows_The_2D_Rules_And_An_Fp32_Live_Grid_Never_Serves_A_Final_Frame()
    {
        var d3d = OdeTraceBackends.D3D11Factory; var vk = OdeTraceBackends.VulkanFactory;
        var rd3d = UserSystemVolumeBackends.D3D11Factory; var rvk = UserSystemVolumeBackends.VulkanFactory;
        var fake = new FakeOdeKernel();
        var ct = TestContext.Current.CancellationToken;
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = null; OdeTraceBackends.VulkanFactory = null;
            UserSystemVolumeBackends.ResetForTests();
            UserSystemVolumeBackends.D3D11Factory = null; UserSystemVolumeBackends.VulkanFactory = null;
            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;

            // A unique text per case keeps the static grid cache from answering.
            FractalParameters P(string tag, BlackHoleGpuPrecision precision)
            {
                var p = PresetParams(16, out _);
                p.UserSysText += "\n// " + tag;
                p.UserSysGpuPrecision = precision;
                return p;
            }

            var off = Calc(P("off", BlackHoleGpuPrecision.Single), gpu: false);
            off.Calculate(ct);
            Assert.Equal("GPU compute off", off.LastGpuRoute.Reason);
            Assert.Equal("CPU", off.LastRaymarchBackend);

            var none = Calc(P("none", BlackHoleGpuPrecision.Single), gpu: true);
            none.Calculate(ct);
            Assert.Equal("no GPU backend", none.LastGrid!.Route.Reason);
            Assert.Equal(GpuRouteState.CpuFallback, none.LastGpuRoute.State);

            var dbl = Calc(P("double", BlackHoleGpuPrecision.Double), gpu: true);
            dbl.Calculate(ct);
            Assert.Equal("fp64 not on GPU yet", dbl.LastGrid!.Route.Reason);

            var attr = P("attractor", BlackHoleGpuPrecision.Single);
            attr.UserSysText = attr.UserSysText.Replace("exit if (x - 1)^2 + v^2 < 0.0025", "attractor right at 1 0 0.3 radius 0.05");
            var a = Calc(attr, gpu: true);
            a.Calculate(ct);
            Assert.Null(a.LastGrid!.Error);
            Assert.Equal("system not on GPU", a.LastGrid.Route.Reason);

            // A device: the fake kernel traces the volume (every traced cell fate 1).
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = () => fake;
            var on = Calc(P("on", BlackHoleGpuPrecision.Single), gpu: true);
            on.Calculate(ct);
            Assert.Equal("Fake (test device), fp32", on.LastGrid!.Backend);
            Assert.Equal("[GPU fp32: test device]", on.LastGpuRoute.StatusTag);
            Assert.Contains("raymarch on the CPU", on.LastGpuRoute.Detail);
            Assert.True(on.LastGrid.FateCells[1] > 0);

            // Live frame, GPU precision Double, live precision Auto: an fp32 grid, marked approximate.
            var pl = P("live", BlackHoleGpuPrecision.Double);
            int before = fake.Traces;
            var live = Calc(pl, gpu: true, live: true);
            live.Calculate(ct);
            Assert.True(live.LastFrameApproximate);
            Assert.True(live.LastGrid!.Approximate);
            Assert.True(fake.Traces > before);
            // Another live frame (a camera move) reuses it: no new trace.
            int afterLive = fake.Traces;
            Calc(pl, gpu: true, live: true).Calculate(ct);
            Assert.Equal(afterLive, fake.Traces);
            // The settle frame (final) traces again in double on the CPU: not the fp32 grid.
            var settle = Calc(pl, gpu: true, live: false);
            settle.Calculate(ct);
            Assert.False(settle.LastFrameApproximate);
            Assert.False(settle.LastGrid!.Approximate);
            Assert.Null(settle.LastGrid.Backend);
            Assert.Equal(afterLive, fake.Traces);
            Assert.NotSame(live.LastGrid, settle.LastGrid);
            // ... and a live frame after it takes the exact grid.
            var again = Calc(pl, gpu: true, live: true);
            again.Calculate(ct);
            Assert.Same(settle.LastGrid, again.LastGrid);
            Assert.False(again.LastFrameApproximate);
        }
        finally
        {
            UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.D3D11Factory = d3d; OdeTraceBackends.VulkanFactory = vk;
            UserSystemVolumeBackends.ResetForTests();
            UserSystemVolumeBackends.D3D11Factory = rd3d; UserSystemVolumeBackends.VulkanFactory = rvk;
        }
    }

    [Fact]
    public void The_Route_Names_Both_Stages()
    {
        var gpuTrace = new UserSystemFateGrid
        {
            Route = GpuRoute.OnDevice("Vulkan", "RTX 5080", "fp32") with { Mode = "fp32" }, Backend = "Vulkan (RTX 5080), fp32",
        };
        var cpuTrace = new UserSystemFateGrid { Route = GpuRoute.Cpu("fp64 not on GPU yet", "detail") };
        var rmGpu = GpuRoute.OnDevice("D3D11", "RTX 5080", "fate raymarch");
        var rmCpu = GpuRoute.Cpu("no GPU backend", "none");

        var both = UserSystemVolumeCalculator.RouteOf(gpuTrace, rmGpu, true);
        Assert.Equal("[GPU fp32: RTX 5080]", both.StatusTag);
        Assert.Contains("raymarch on D3D11 on RTX 5080: fate raymarch", both.Detail);

        var rmOnly = UserSystemVolumeCalculator.RouteOf(cpuTrace, rmGpu, true);
        Assert.Equal("[GPU raymarch: RTX 5080]", rmOnly.StatusTag);
        Assert.Contains("trace on the CPU (fp64 not on GPU yet: detail)", rmOnly.Detail);

        var cpuOnly = UserSystemVolumeCalculator.RouteOf(cpuTrace, rmCpu, false);
        Assert.Equal("[CPU: fp64 not on GPU yet]", cpuOnly.StatusTag);
        Assert.Contains("raymarch on the CPU (no GPU backend)", cpuOnly.Detail);
    }

    [Fact]
    public void The_Raymarch_Switch_Is_In_The_Env_Catalog()
    {
        var e = EnvVarCatalog.All.Single(x => x.Name == UserSystemVolumeBackends.EnvName);
        Assert.True(e.AffectsRender);
        Assert.Equal(UserSystemVolumeBackends.Choice.Cpu, UserSystemVolumeBackends.Parse("cpu"));
        Assert.Equal(UserSystemVolumeBackends.Choice.Vulkan, UserSystemVolumeBackends.Parse("vk"));
        Assert.Equal(UserSystemVolumeBackends.Choice.Auto, UserSystemVolumeBackends.Parse(""));
    }
}
