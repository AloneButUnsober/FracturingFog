// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2253: --usvolprobe [W H] [grids...] [warp]. The User System Volume's two GPU routes on every backend,
// on the "User System Volume - Duffing over Damping" preset at each grid size (default 64 and 96):
//
//  - the grid trace: the CPU (fp64, the preset's precision) against the GPU ODE route in fp32 (D3D11
//    hardware, Vulkan; WARP with "warp", slow) through the real path (UserSystemFateVolume.Build with
//    a frame, GPU forced): first frame (with the compile) and second frame, the speed-up, cells whose
//    fate differs from the CPU's on the interior (3 x 3 x 3 neighbourhood of one fate) and on the
//    boundary, the CPU's own floor (its fates at the fp32 kernel's tolerance), and the longest pass;
//  - the fate raymarch: the CPU reference against the kernels (D3D11 hardware + WARP, Vulkan): first
//    frame (field upload + march) and second frame (march only), pixels with a channel more than 2
//    units off, the largest difference, pixels whose depth is more than two steps off, the longest pass.
//
// Exits 1 when a trace differs on more than max(1 in 10,000, twice the CPU floor) interior cells or on
// more than 5 % of the boundary cells, a raymarch has more than 0.5 % of pixels more than 2 units off
// (or the depth off), or a hardware backend runs a pass past 1 s (half the Windows GPU timeout). The
// cost table in the #2253 PR comes from this probe (RTX 5080 and GT 710).

using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog.Calculators.Gpu;
using FracturingFog.CosmicWeb;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;

namespace FracturingFog
{
    internal static class UserSystemVolumeProbe
    {
        public const double MaxOffFraction = 0.005;
        public const int ChannelTolerance = 2;
        public const double BoundaryShare = 0.05;
        public const double MaxPassMs = 1000;
        private const string Preset = "User System Volume - Duffing over Damping";

        private sealed class Frame : ILiveFrameCalculator
        {
            public bool LiveFrame { get; set; }
            public LivePrecision LivePrecision { get; set; }
            public bool LastFrameApproximate => false;
            public bool? GpuComputeAllowed { get; set; } = true;
        }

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

        public static int Run(string[] args)
        {
            var nums = args.Skip(1).Select(a => int.TryParse(a, out int v) ? v : -1).ToArray();
            bool warpTrace = args.Skip(1).Any(a => a.Equals("warp", StringComparison.OrdinalIgnoreCase));
            int w = nums.Length >= 2 && nums[0] > 0 ? nums[0] : 960;
            int h = nums.Length >= 2 && nums[1] > 0 ? nums[1] : 600;
            var grids = nums.Length > 2 ? nums.Skip(2).Where(v => v > 0).ToArray() : new[] { 64, 96 };
            var region = FractalRegionLibrary.Instance.BuiltIns.Single(r => r.Name == Preset);
            Console.WriteLine($"usvolprobe {w}x{h}, preset \"{Preset}\"");
            int failures = 0;
            var saveD3d = OdeTraceBackends.D3D11Factory;
            var saveVk = OdeTraceBackends.VulkanFactory;
            try
            {
                foreach (int g0 in grids)
                {
                    var p = new FractalParameters();
                    region.Params!.ApplyTo(p);
                    int g = UserSystemFateVolume.SanitiseGrid(g0);
                    p.UserSysVolumeGrid = g;
                    var box = UserSystemLaunchBox.Of(p);
                    var sw = Stopwatch.StartNew();
                    var cpu = UserSystemFateVolume.Build(p, box, g);
                    double cpuMs = sw.Elapsed.TotalMilliseconds;
                    if (cpu.Error != null) { Console.WriteLine($"  grid {g}^3: {cpu.Error}"); failures++; continue; }
                    var pf = new FractalParameters();
                    region.Params!.ApplyTo(pf);
                    pf.UserSysVolumeGrid = g;
                    pf.UserSysTolerance = Math.Max(pf.UserSysTolerance, OdeTraceBackends.SingleMinRelTol) * (1.0 + 1e-12);
                    var floorGrid = UserSystemFateVolume.Build(pf, box, g);
                    var inn = Interior(cpu.Fates, g);
                    int interior = inn.Count(x => x), boundary = inn.Length - interior, floor = 0;
                    for (int i = 0; i < inn.Length; i++) if (inn[i] && floorGrid.Fates[i] != cpu.Fates[i]) floor++;
                    int allowed = Math.Max(interior / 10_000, 2 * floor);
                    Console.WriteLine($"  grid {g}^3 ({g * g * g:N0} cells): CPU trace (fp64) {cpuMs,8:0} ms; {interior:N0} interior / {boundary:N0} boundary; CPU floor {floor}");

                    // ── The trace on the GPU ODE route (fp32), through UserSystemFateVolume.Build. ──
                    void Trace(string name, Func<IOdeTraceKernel?> make, OdeTraceBackends.Choice choice)
                    {
                        IOdeTraceKernel? k;
                        try { k = make(); } catch (Exception ex) { Console.WriteLine($"    trace {name,-16} SKIP: {ex.Message}"); return; }
                        if (k == null) { Console.WriteLine($"    trace {name,-16} SKIP: unavailable"); return; }
                        OdeTraceBackends.ResetForTests();
                        OdeTraceBackends.D3D11Factory = choice == OdeTraceBackends.Choice.D3D11 ? () => k : null;
                        OdeTraceBackends.VulkanFactory = choice == OdeTraceBackends.Choice.Vulkan ? () => k : null;
                        OdeTraceBackends.Selection = choice;
                        UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Gpu;
                        var ps = new FractalParameters();
                        region.Params!.ApplyTo(ps);
                        ps.UserSysVolumeGrid = g;
                        ps.UserSysGpuPrecision = BlackHoleGpuPrecision.Single;
                        var t = Stopwatch.StartNew();
                        var first = UserSystemFateVolume.Build(ps, box, g, new Frame());
                        double firstMs = t.Elapsed.TotalMilliseconds;
                        t.Restart();
                        var gpu = UserSystemFateVolume.Build(ps, box, g, new Frame());
                        double ms = t.Elapsed.TotalMilliseconds;
                        if (gpu.Backend == null)
                        {
                            Console.WriteLine($"    trace {name,-16} FAIL: not on the GPU ({gpu.Route.Reason}: {gpu.Route.Detail})");
                            failures++;
                            OdeTraceBackends.ResetForTests();
                            return;
                        }
                        int inDiff = 0, edgeDiff = 0;
                        for (int i = 0; i < inn.Length; i++)
                        {
                            if (gpu.Fates[i] == cpu.Fates[i]) continue;
                            if (inn[i]) inDiff++; else edgeDiff++;
                        }
                        bool fail = inDiff > allowed || edgeDiff > BoundaryShare * boundary;
                        double pass = k.LongestPassMs;
                        bool longPass = !name.Contains("WARP") && pass > MaxPassMs;
                        if (fail || longPass) failures++;
                        Console.WriteLine($"    trace {name,-16} first {firstMs,8:0} ms, then {ms,8:0} ms ({cpuMs / Math.Max(1e-9, ms):0.0}x); differs: {inDiff} interior (allowed {allowed}), " +
                                          $"{edgeDiff} boundary ({(double)edgeDiff / Math.Max(1, boundary):P2}) {(fail ? "FAIL" : "")}; longest pass {pass:0} ms{(longPass ? " FAIL (TDR risk)" : "")}  [{k.DeviceName}]");
                        OdeTraceBackends.ResetForTests();   // disposes k
                    }
                    Trace("D3D11 hardware", () => OdeD3D11Kernel.TryCreateWithOwnDevice(), OdeTraceBackends.Choice.D3D11);
                    if (warpTrace) Trace("D3D11 WARP", () => OdeD3D11Kernel.TryCreateWithOwnDevice(warp: true), OdeTraceBackends.Choice.D3D11);
                    Trace("Vulkan", () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext(), OdeTraceBackends.Choice.Vulkan);

                    // ── The fate raymarch on the CPU grid. ──
                    var cam = UserSystemVolumeCalculator.CameraFor(p, region.Zoom, w, h);
                    var vp = UserSystemVolumeCalculator.ParamsFor(p, cam, g, 0xFF101820u);
                    var colours = cpu.Colours(UserSystemCalculator.ColourFn(new HsvPalette(), 256, UserSystemScene.Build(p)));
                    var cover = UserSystemFateVolume.Coverage(cpu, p.UserSysVolumeShow, p.UserSysVolumeFate);
                    var (r, gr, b) = UserSystemFateVolume.Premultiplied(colours, cover);
                    sw.Restart();
                    var cpuFrame = UserSystemFateVolume.Render(vp, cover, r, gr, b);
                    double cpuRm = sw.Elapsed.TotalMilliseconds;
                    sw.Restart();
                    var field = UserSystemVolumeCalculator.FieldFor(g, colours, cover);
                    double packMs = sw.Elapsed.TotalMilliseconds;
                    Console.WriteLine($"    raymarch CPU reference   {cpuRm,8:0} ms ({p.UserSysVolumeShow}, {vp.Steps} steps); field pack + smooth {packMs:0} ms");
                    if (field == null) { Console.WriteLine("    raymarch: the field does not pack (coverage not 0 / 1) FAIL"); failures++; continue; }
                    void March(string name, Func<IUserSystemVolumeKernel?> make)
                    {
                        IUserSystemVolumeKernel? k;
                        try { k = make(); } catch (Exception ex) { Console.WriteLine($"    raymarch {name,-15} SKIP: {ex.Message}"); return; }
                        if (k == null) { Console.WriteLine($"    raymarch {name,-15} SKIP: unavailable"); return; }
                        using (k)
                        {
                            var t = Stopwatch.StartNew();
                            var f1 = k.Render(vp, field, CancellationToken.None);
                            double first = t.Elapsed.TotalMilliseconds;
                            t.Restart();
                            var f2 = k.Render(vp, field, CancellationToken.None);
                            double second = t.Elapsed.TotalMilliseconds;
                            if (f1 == null || f2 == null) { Console.WriteLine($"    raymarch {name,-15} FAIL: {k.LastError}"); failures++; return; }
                            int off = 0, maxd = 0, depthOff = 0;
                            for (int i = 0; i < cpuFrame.Colour.Length; i++)
                            {
                                uint a = cpuFrame.Colour[i], c = f2.Colour[i];
                                int d = 0;
                                for (int s = 0; s < 24; s += 8) d = Math.Max(d, Math.Abs((int)((a >> s) & 0xFF) - (int)((c >> s) & 0xFF)));
                                maxd = Math.Max(maxd, d);
                                if (d > ChannelTolerance) off++;
                                if (float.IsFinite(cpuFrame.Depth[i]) && !(Math.Abs(f2.Depth[i] - cpuFrame.Depth[i]) <= 2 * vp.Ds)) depthOff++;
                            }
                            double frac = (double)off / cpuFrame.Colour.Length;
                            bool ok = frac <= MaxOffFraction && depthOff <= MaxOffFraction * cpuFrame.Colour.Length;
                            bool longPass = !name.Contains("WARP") && k.LongestPassMs > MaxPassMs;
                            if (!ok || longPass) failures++;
                            Console.WriteLine($"    raymarch {name,-15} first {first,7:0} ms, then {second,7:0} ms ({cpuRm / Math.Max(1e-9, second):0.0}x); {off} px >{ChannelTolerance} off ({frac:P3}), max {maxd}, " +
                                              $"{depthOff} depth off {(ok ? "" : "FAIL")}; longest pass {k.LongestPassMs:0} ms{(longPass ? " FAIL (TDR risk)" : "")}  [{k.DeviceName}]");
                        }
                    }
                    March("D3D11 hardware", () => UserSystemVolumeD3D11Kernel.TryCreateWithOwnDevice());
                    March("D3D11 WARP", () => UserSystemVolumeD3D11Kernel.TryCreateWithOwnDevice(warp: true));
                    March("Vulkan", () => FracturingFog.Rendering.Vulkan.UserSystemVolumeVulkanKernel.TryCreateWithOwnContext());
                }
            }
            finally
            {
                OdeTraceBackends.ResetForTests();
                OdeTraceBackends.D3D11Factory = saveD3d;
                OdeTraceBackends.VulkanFactory = saveVk;
                OdeTraceBackends.Selection = OdeTraceBackends.Choice.Auto;
                UserSystemCalculator.GpuSelection = OdeGpuRoute.Mode.Auto;
            }
            return failures == 0 ? 0 : 1;
        }
    }
}
