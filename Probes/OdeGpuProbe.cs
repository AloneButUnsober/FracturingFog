// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2049: --odegpuprobe [W H] [family] [preset...]. The GPU ODE template on each ported family
// (henonheiles, threebody, spinningbinary, usersystem, magbh, mixmaster, bhring; default: all) against the CPU trace, on each named preset (default:
// every built-in preset of the family that integrates an ODE): D3D11 on the hardware device and
// on WARP, and Vulkan, in double and single precision. Prints the time per frame and the pixels
// whose outcome differs from the CPU, split into interior pixels (all 8 CPU neighbours share the
// outcome) and edge pixels, and the floor any trace that is not bit-identical meets: the CPU
// against itself with its tolerance moved by one part in 10^12.
// #2049 part B: --odegpuprobe solid [W H] [gpu] [single] [family] [preset...]. Solid blocks on every
// preset of the nine basin families (these, userpotential and userhamiltonian), flat colours: filled
// share, pixels off the full flat render, both times, on the CPU, or with gpu on the GPU. A pixel may
// differ only inside a tile whose ring is one colour (an island the ring cannot see); any other fails.
// On the GPU a second full frame is traced as well: where a trajectory is split into passes depends on
// timing, and the last bits with it, so traced pixels on a chaotic boundary can differ between any two
// frames. There the traced pixels may differ on max(1 in 10,000, twice what the two full frames do).
// Exits 1 when a double kernel differs on more interior pixels than max(1 in 10,000 (the #1972
// standard), twice that floor) — the rule accepted in #2054. The tables in the #2049 PRs come
// from this probe.
// #2215: each backend runs fp32 before fp64 on one kernel (the live view's order: a live fp32 frame,
// then the settle frame at the family's precision), and every line reports the longest single pass.
// A hardware backend fails when a pass runs past MaxPassMs (half the Windows GPU timeout): the
// shared step budget once started the fp64 settle on a 10.5 s pass. Run at 1280 728 or more to cover
// several chunks (2^18 items each); the default size fits in one.
// #2162: usersystem (the system text emitted as HLSL). Its fp32 trace fails the probe when it
// differs on more interior pixels than max(1 in 10,000, twice the fp32 floor): what the CPU itself
// moves at the tolerance the fp32 kernel runs (the requested one floored at
// OdeTraceBackends.SingleMinRelTol / SingleMinAbsTol), or the floor above when that is larger.
// #2163: its fp64 trace (the software double library) is held to the double rule above, and the
// pointwise check runs in fp64 too (tolerance 1e-12 relative to max(1, |cpu|)).
// #2163: --odegpuprobe functions checks the library itself (SoftDoubleCheck) on each backend.
// #2280: --odegpuprobe nanstep checks that a step with a NaN stage is rejected (GpuNanStepCheck) on
// each backend, fp32 and fp64, unrolled and stage-loop forms.
// #2163: magbh, mixmaster and bhring (the Fates view): the families that waited for the library, held
// to the double rule. Mixmaster runs double only (no fp32 line); Black Hole + Ring's Section view has
// no GPU form (skipped).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Rendering;
using FracturingFog.Scattering;

namespace FracturingFog
{
    internal static class OdeGpuProbe
    {
        public const double MaxInteriorShare = 1e-4;
        /// <summary>#2215 — the longest pass a hardware backend may run: half the ~2 s Windows GPU timeout (TDR).</summary>
        public const double MaxPassMs = 1000;

        /// <summary>One family's view of a preset: the GPU item rule, the CPU outcome, the job and the GPU outcome.</summary>
        private sealed class Adapter
        {
            public required Func<double, double, double[], bool> Launch;   // (a, b, state) -> integrate on the GPU?
            public required Func<double, double, int> CpuGate;             // CPU outcome at (a, b)
            public required Func<double, double, int> CpuGatePerturbed;    // same, tolerance x (1 + 1e-12)
            public Func<double, double, int>? CpuGateFp32Tolerance;        // #2162: same, at the fp32 kernel's floored tolerance
                public Func<IOdeTraceKernel, string>? Pointwise;               // #2162: emitted HLSL vs the CPU delegate on random states
            public required Func<bool, OdeJobTemplate> Job;
            public required Func<OdeResult, int, int> GpuGate;
            public required Func<int, int, double, double, double, (double, double)> PlaneAt;
        }

        private static int s_w, s_h;

        private static Adapter? AdapterFor(FractalRegion region)
        {
            var p = new FractalParameters();
            region.Params!.ApplyTo(p);
            var p2 = new FractalParameters();
            region.Params!.ApplyTo(p2);
            switch (region.FractalType)
            {
                case FractalType.HenonHeilesBasins:
                {
                    var scene = HenonHeilesScene.Build(p);
                    p2.HenonHeilesTolerance *= 1.0 + 1e-12;
                    var scene2 = HenonHeilesScene.Build(p2);
                    return new Adapter
                    {
                        Launch = (a, b, s) => scene.LaunchState(a, b, s) && s[0] * s[0] + s[1] * s[1] <= 4.0,
                        CpuGate = (a, b) => { Span<double> s = stackalloc double[4]; return scene.Trace(a, b, s).Exit; },
                        CpuGatePerturbed = (a, b) => { Span<double> s = stackalloc double[4]; return scene2.Trace(a, b, s).Exit; },
                        Job = single => new OdeJobTemplate(HenonHeilesGpu.Family, new[] { scene.TimeCap }, scene.Settings.RelTol,
                            scene.Settings.AbsTol, scene.Settings.InitialStep, scene.Settings.MaxSteps, single),
                        GpuGate = (r, i) => HenonHeilesGpu.OutcomeOf(r, i).Exit,
                        PlaneAt = (x, y, cx, cy, z) => HenonHeilesCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z),
                    };
                }
                case FractalType.ThreeBodyBasins:
                {
                    if (p.ThreeBodyView == ThreeBodyView.LagrangeBasins) return null;   // a Newton map, CPU only
                    var scene = ThreeBodyScene.Build(p);
                    p2.ThreeBodyTolerance *= 1.0 + 1e-12;
                    var scene2 = ThreeBodyScene.Build(p2);
                    double e2 = scene.EscapeRadius * scene.EscapeRadius;
                    return new Adapter
                    {
                        Launch = (a, b, s) => scene.LaunchState(a, b, s) && a * a + b * b <= e2,
                        CpuGate = (a, b) => { Span<double> s = stackalloc double[4]; return scene.Trace(a, b, s).Gate; },
                        CpuGatePerturbed = (a, b) => { Span<double> s = stackalloc double[4]; return scene2.Trace(a, b, s).Gate; },
                        Job = single => ThreeBodyGpu.Job(scene, single),
                        GpuGate = (r, i) => ThreeBodyGpu.OutcomeOf(r, i).Gate,
                        PlaneAt = (x, y, cx, cy, z) => ThreeBodyCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z),
                    };
                }
                case FractalType.SpinningBinaryBasins:
                {
                    var scene = SpinningBinaryScene.Build(p);
                    p2.SpinBinTolerance *= 1.0 + 1e-12;
                    var scene2 = SpinningBinaryScene.Build(p2);
                    return new Adapter
                    {
                        Launch = (a, b, s) => { scene.LaunchState(a, b, s); return true; },
                        CpuGate = (a, b) => { Span<double> s = stackalloc double[SpinningBinarySystem.StateSize]; return scene.Trace(a, b, s).Gate; },
                        CpuGatePerturbed = (a, b) => { Span<double> s = stackalloc double[SpinningBinarySystem.StateSize]; return scene2.Trace(a, b, s).Gate; },
                        Job = single => SpinningBinaryGpu.Job(scene, single),
                        GpuGate = (r, i) => SpinningBinaryGpu.OutcomeOf(scene, r, i).Gate,
                        PlaneAt = (x, y, cx, cy, z) => SpinningBinaryCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z),
                    };
                }
                case FractalType.UserSystemBasins:
                {
                    // #2162 — the system text on the GPU (#2249: attractor rules, sections and maps too).
                    var scene = UserSystemScene.Build(p);
                    if (scene.Model.Error != null) return null;
                    if (UserSystemGpu.For(scene.Model).Family == null) return null;   // no GPU form (past the node budget)
                    p2.UserSysTolerance *= 1.0 + 1e-12;
                    var scene2 = UserSystemScene.Build(p2);
                    var p3 = new FractalParameters();
                    region.Params!.ApplyTo(p3);
                    p3.UserSysTolerance = Math.Max(p3.UserSysTolerance, OdeTraceBackends.SingleMinRelTol) * (1.0 + 1e-12);
                    var scene3 = UserSystemScene.Build(p3);
                    static int Code(in UserSystemOutcome o) => o.Valid ? o.Gate : -2;
                    return new Adapter
                    {
                        Launch = (a, b, s) => scene.NeedsIntegration(a, b, s),
                        CpuGate = (a, b) => { Span<double> s = stackalloc double[16]; return Code(scene.Trace(a, b, s)); },
                        CpuGatePerturbed = (a, b) => { Span<double> s = stackalloc double[16]; return Code(scene2.Trace(a, b, s)); },
                        CpuGateFp32Tolerance = (a, b) => { Span<double> s = stackalloc double[16]; return Code(scene3.Trace(a, b, s)); },
                        Pointwise = k => PointwiseUserSystem(k, scene, single: true)
                                         + (k.SupportsDouble ? "\n    " + new string(' ', 27) + "fp64: " + PointwiseUserSystem(k, scene, single: false) : ""),
                        Job = single => UserSystemGpu.Job(scene, single, out _)!,
                        GpuGate = (r, i) => Code(UserSystemGpu.OutcomeOf(scene, r, i)),
                        PlaneAt = (x, y, cx, cy, z) => UserSystemCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z),
                    };
                }
                case FractalType.MagnetisedBlackHole:
                {
                    var scene = MagnetisedBhScene.Build(p);
                    p2.MagBhTolerance *= 1.0 + 1e-12;
                    var scene2 = MagnetisedBhScene.Build(p2);
                    return new Adapter
                    {
                        Launch = (a, c, s) => MagnetisedBhGpu.Launch(scene, a, c, s),
                        CpuGate = (a, c) => { Span<double> s = stackalloc double[MagnetisedBhGpu.StateSize]; return scene.Trace(a, c, s).Gate; },
                        CpuGatePerturbed = (a, c) => { Span<double> s = stackalloc double[MagnetisedBhGpu.StateSize]; return scene2.Trace(a, c, s).Gate; },
                        Job = single => MagnetisedBhGpu.Job(scene, single),
                        GpuGate = (r, i) => MagnetisedBhGpu.OutcomeOf(r, i).Gate,
                        PlaneAt = (x, y, cx, cy, z) => MagnetisedBlackHoleCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z),
                    };
                }
                case FractalType.MixmasterBasins:
                {
                    var scene = MixmasterScene.Build(p);
                    p2.MixTolerance *= 1.0 + 1e-12;
                    var scene2 = MixmasterScene.Build(p2);
                    return new Adapter
                    {
                        Launch = (x, y, s) => scene.LaunchState(x, y, s),
                        CpuGate = (x, y) => { Span<double> s = stackalloc double[MixmasterGpu.StateSize]; return scene.Trace(x, y, s).Gate; },
                        CpuGatePerturbed = (x, y) => { Span<double> s = stackalloc double[MixmasterGpu.StateSize]; return scene2.Trace(x, y, s).Gate; },
                        Job = _ => MixmasterGpu.Job(scene),   // double only
                        GpuGate = (r, i) => MixmasterGpu.OutcomeOf(r, i).Gate,
                        PlaneAt = (x, y, cx, cy, z) => MixmasterCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z),
                    };
                }
                case FractalType.BlackHoleRingOrbits:
                {
                    if (p.BhRingView != BlackHoleRingView.Fates) return null;   // the Section view stays on the CPU
                    var scene = BhRingScene.Build(p);
                    p2.BhRingTolerance *= 1.0 + 1e-12;
                    var scene2 = BhRingScene.Build(p2);
                    // λ on the equator depends on r only (one value per pixel column, as the calculator computes it).
                    var lam = new System.Collections.Concurrent.ConcurrentDictionary<double, double>();
                    double Lam(double r) => lam.GetOrAdd(r, rr => rr > BhRingSystem.CaptureR ? scene.EquatorLambda(rr) : double.NaN);
                    bool LaunchAt(double r, double ur, Span<double> s) { double l = Lam(r); return double.IsFinite(l) && scene.LaunchState(r, ur, s, l); }
                    int Cpu(BhRingScene sc, double r, double ur)
                    {
                        Span<double> s = stackalloc double[BlackHoleRingGpu.StateSize];
                        if (!LaunchAt(r, ur, s)) return -2;
                        var sys = sc.System(sc.FateTime);
                        var settings = sc.Settings;
                        ScatteringIntegrator.Trace(ref sys, s, in settings);
                        return sys.Gate;
                    }
                    return new Adapter
                    {
                        Launch = (r, ur, s) => LaunchAt(r, ur, s),
                        CpuGate = (r, ur) => Cpu(scene, r, ur),
                        CpuGatePerturbed = (r, ur) => Cpu(scene2, r, ur),
                        Job = _ => BlackHoleRingGpu.Job(scene),
                        GpuGate = (r, i) => BlackHoleRingGpu.OutcomeOf(r, i).Gate,
                        PlaneAt = (x, y, cx, cy, z) => BlackHoleRingCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z, scene.VelocityScale),
                    };
                }
                default:
                    return null;
            }
        }

        public static int Run(string[] args)
        {
            var nums = args.Skip(1).Select(a => int.TryParse(a, out int v) ? v : -1).Where(v => v >= 0).ToArray();   // [W H] in any place
            int w = s_w = nums.Length >= 2 && nums[0] > 0 ? nums[0] : 480;
            int h = s_h = nums.Length >= 2 && nums[1] > 0 ? nums[1] : 300;
            var words = args.Skip(1).Where(a => !int.TryParse(a, out _)).ToArray();
            if (words.Contains("functions")) return Functions();
            if (words.Contains("nanstep")) return NanStep();
            var families = new Dictionary<string, FractalType>
            {
                ["henonheiles"] = FractalType.HenonHeilesBasins, ["threebody"] = FractalType.ThreeBodyBasins,
                ["spinningbinary"] = FractalType.SpinningBinaryBasins, ["usersystem"] = FractalType.UserSystemBasins,
                ["magbh"] = FractalType.MagnetisedBlackHole, ["mixmaster"] = FractalType.MixmasterBasins,
                ["bhring"] = FractalType.BlackHoleRingOrbits,
            };
            var wantTypes = words.Where(families.ContainsKey).Select(x => families[x]).ToHashSet();
            var names = words.Where(x => !families.ContainsKey(x)).ToArray();
            if (words.Contains("solid"))
            {
                var extra = new Dictionary<string, FractalType> { ["userpotential"] = FractalType.UserPotentialBasins, ["userhamiltonian"] = FractalType.UserHamiltonianBasins };
                foreach (var x in words.Where(extra.ContainsKey)) wantTypes.Add(extra[x]);
                if (wantTypes.Count == 0) wantTypes = families.Values.Concat(extra.Values).ToHashSet();
                return Solid(words, wantTypes, names.Where(x => x is not ("solid" or "gpu" or "single") && !extra.ContainsKey(x)).ToArray(), w, h);
            }
            if (wantTypes.Count == 0) wantTypes = families.Values.ToHashSet();
            var regions = FractalRegionLibrary.Instance.BuiltIns.Where(r => wantTypes.Contains(r.FractalType)
                && (names.Length == 0 || names.Contains(r.Name))).ToArray();
            int failures = 0;
            Console.WriteLine($"odegpuprobe {w}x{h}");
            var state = new double[16];   // launch-state scratch, shared by every preset
            foreach (var region in regions)
            {
                var ad = AdapterFor(region);
                if (ad == null) { Console.WriteLine($"  {region.Name}: not an ODE view, or no GPU form (skipped)"); continue; }
                (double, double) View(int idx) => ad.PlaneAt(idx % w, idx / w, region.CenterX, region.CenterY, region.Zoom);

                var cpu = new int[w * h];
                var items = new List<int>();
                for (int i = 0; i < w * h; i++)
                {
                    var (a, b) = View(i);
                    if (ad.Launch(a, b, state)) items.Add(i); else cpu[i] = -2;
                }
                var sw = Stopwatch.StartNew();
                Parallel.For(0, items.Count, k => { var (a, b) = View(items[k]); cpu[items[k]] = ad.CpuGate(a, b); });
                double cpuMs = sw.Elapsed.TotalMilliseconds;
                bool Interior(int i)
                {
                    int x = i % w, y = i / w;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h || cpu[yy * w + xx] != cpu[i]) return false;
                        }
                    return true;
                }
                int interiorCount = items.Count(Interior);
                Console.WriteLine($"  {region.Name}: {items.Count:N0} traced ({interiorCount:N0} interior)");
                Console.WriteLine($"    CPU fp64 ({Environment.ProcessorCount} threads)   {cpuMs,9:0} ms");
                int selfIn = 0, selfEdge = 0;
                object gate = new();
                Parallel.For(0, items.Count, k =>
                {
                    var (a, b) = View(items[k]);
                    if (ad.CpuGatePerturbed(a, b) == cpu[items[k]]) return;
                    lock (gate) { if (Interior(items[k])) selfIn++; else selfEdge++; }
                });
                Console.WriteLine($"    CPU, tolerance x(1+1e-12)              differs: {selfIn} interior ({(double)selfIn / Math.Max(1, interiorCount):P3}), {selfEdge} edge   [sensitivity floor]");
                int allowed = Math.Max((int)Math.Floor(MaxInteriorShare * interiorCount), 2 * selfIn);
                int allowed32 = -1;
                if (ad.CpuGateFp32Tolerance is { } fp32Gate)
                {
                    int tolIn = 0, tolEdge = 0;
                    var tolSw = Stopwatch.StartNew();
                    Parallel.For(0, items.Count, k =>
                    {
                        var (a, b) = View(items[k]);
                        if (fp32Gate(a, b) == cpu[items[k]]) return;
                        lock (gate) { if (Interior(items[k])) tolIn++; else tolEdge++; }
                    });
                    allowed32 = Math.Max((int)Math.Floor(MaxInteriorShare * interiorCount), 2 * Math.Max(selfIn, tolIn));
                    Console.WriteLine($"    CPU, at the fp32 kernel's tolerance        differs: {tolIn} interior ({(double)tolIn / Math.Max(1, interiorCount):P3}), {tolEdge} edge   [fp32 floor; allowed {allowed32}]");
                    Console.WriteLine($"    CPU fp64 at the fp32 tolerance {tolSw.Elapsed.TotalMilliseconds,9:0} ms   [how much of the GPU's lead is the looser tolerance]");
                }

                void Try(string name, Func<IOdeTraceKernel?> make)
                {
                    IOdeTraceKernel? k;
                    try { k = make(); } catch (Exception ex) { Console.WriteLine($"    {name,-26} SKIP: {ex.Message}"); return; }
                    if (k == null) { Console.WriteLine($"    {name,-26} SKIP: unavailable"); return; }
                    using (k)
                    {
                        if (ad.Pointwise != null) Console.WriteLine($"    {name + " pointwise",-26} {ad.Pointwise(k)}");
                        foreach (bool single in new[] { true, false })   // #2215: the live view's order
                        {
                            string label = $"{name} {(single ? "fp32" : "fp64")}";
                            if (!single && !k.SupportsDouble) { Console.WriteLine($"    {label,-26} SKIP: no fp64"); continue; }
                            var t = ad.Job(single);
                            if (single && t.DoubleOnly) { Console.WriteLine($"    {label,-26} SKIP: double only"); continue; }
                            OdeJob JobFor(IReadOnlyList<int> list) => new()
                            {
                                Family = t.Family, FamilyParams = t.FamilyParams, RelTol = t.RelTol, AbsTol = t.AbsTol,
                                InitialStep = t.InitialStep, MaxSteps = t.MaxSteps, Count = list.Count, Single = single,
                                Launches = (first, n, dst) =>
                                {
                                    int dim = t.Family.Dimension;
                                    var s = new double[16];
                                    for (int i = 0; i < n; i++)
                                    {
                                        var (a, b) = View(list[first + i]);
                                        ad.Launch(a, b, s);
                                        Array.Copy(s, 0, dst, i * dim, dim);
                                    }
                                },
                            };
                            k.Trace(JobFor(items.Take(Math.Min(items.Count, 64)).ToList()));   // warm (compile)
                            var tw = Stopwatch.StartNew();
                            var r = k.Trace(JobFor(items));
                            double ms = tw.Elapsed.TotalMilliseconds;
                            if (r == null) { Console.WriteLine($"    {label,-26} FAIL: {k.LastError}"); if (!single || ad.CpuGateFp32Tolerance != null) failures++; continue; }
                            int inDiff = 0, edgeDiff = 0;
                            for (int q = 0; q < items.Count; q++)
                            {
                                if (ad.GpuGate(r, q) == cpu[items[q]]) continue;
                                if (Interior(items[q])) inDiff++; else edgeDiff++;
                            }
                            double share = interiorCount > 0 ? (double)inDiff / interiorCount : 0;
                            bool fail = single ? allowed32 >= 0 && inDiff > allowed32 : inDiff > allowed;
                            bool longPass = !name.Contains("WARP") && k.LongestPassMs > MaxPassMs;   // #2215: TDR risk
                            if (fail || longPass) failures++;
                            Console.WriteLine($"    {label,-26} {ms,9:0} ms ({cpuMs / Math.Max(1e-9, ms):0.0}x); differs: {inDiff} interior ({share:P3}), {edgeDiff} edge {(fail ? "FAIL" : "")}; longest pass {k.LongestPassMs:0} ms{(longPass ? " FAIL (TDR risk)" : "")}  [{k.DeviceName}]");
                        }
                    }
                }
                Try("D3D11 hardware", () => OdeD3D11Kernel.TryCreateWithOwnDevice());
                Try("D3D11 WARP", () => OdeD3D11Kernel.TryCreateWithOwnDevice(warp: true));
                Try("Vulkan", () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext());
            }
            return failures == 0 && s_pointwiseFail == 0 ? 0 : 1;
        }

        /// <summary>#2162 — the emitted HLSL against the CPU delegate on 4096 random states in [-3, 3]
        /// (rounded to single precision in fp32, params too), before any integration: the worst rate
        /// error relative to max(1, |cpu|) and the states whose exit fate differs. Fails (counted by
        /// the caller through the printed verdict) past the stated tolerance (1e-4 in fp32, #2163:
        /// 1e-12 in fp64) or 1 state in 1,000.</summary>
        private static string PointwiseUserSystem(IOdeTraceKernel k, UserSystemScene scene, bool single)
        {
            var m = scene.Model;
            int dim = m.Dimension, n = m.N, count = 4096;
            double tol = single ? 1e-4 : 1e-12;
            var rng = new Random(2162);
            var states = new double[count * dim];
            for (int i = 0; i < states.Length; i++) { double v = rng.NextDouble() * 6.0 - 3.0; states[i] = single ? (float)v : v; }
            var pv = scene.ParamValues.Select(v => single ? (double)(float)v : v).ToArray();
            const double t = 3.25, timeCap = 200.0, stepCap = 0.25;
            var g = UserSystemGpu.Probe(k, m, states, count, pv, t, timeCap, stepCap, single: single);
            if (g == null) { s_pointwiseFail++; return "FAIL: " + k.LastError; }
            var cpu = new UserSystemSystem
            {
                Model = m, Vars = new double[Math.Max(32, m.VarCount)], Out = new double[256],
                TimeCap = timeCap, StepCap = stepCap, ClipToCap = m.System!.Classify != null, Time = t, Gate = -1, SettleIn = -1,
            };
            for (int q = 0; q < pv.Length; q++) cpu.Vars[n + 1 + q] = pv[q];
            var ds = new double[dim];
            double worst = 0;
            int off = 0, fates = 0;
            for (int i = 0; i < count; i++)
            {
                var st = new ReadOnlySpan<double>(states, i * dim, dim);
                cpu.Derivative(st, ds);
                bool bad = false;
                for (int q = 0; q < dim; q++)
                {
                    double c = ds[q], gq = g[i].Rates[q];
                    if (!double.IsFinite(c) || !double.IsFinite(gq)) { bad |= double.IsFinite(c) != double.IsFinite(gq); continue; }
                    double e = Math.Abs(gq - c) / Math.Max(1.0, Math.Abs(c));
                    if (e > tol) bad = true; else worst = Math.Max(worst, e);
                }
                if (bad) off++;
                cpu.Gate = -1; cpu.SettleIn = -1;
                var f = cpu.Classify(st, out _);
                int wantFate = f == ScatterFate.Escaped ? 2 : f == ScatterFate.Running ? 0 : 3;
                int wantBody = f == ScatterFate.Escaped ? cpu.Gate : f == ScatterFate.Running ? -1 : UserSystemGpu.TimeLimitBody;
                if (f == ScatterFate.Undecided && cpu.Time < timeCap) wantBody = -1;
                if (g[i].Fate != wantFate || g[i].Body != wantBody) fates++;
            }
            bool fail = off > count / 1000 || fates > count / 1000;
            if (fail) s_pointwiseFail++;
            return $"worst rate error {worst:E2} (tolerance {tol:0e0}); {off} states off in the rates, {fates} in the exit fate, of {count}{(fail ? " FAIL" : "")}";
        }

        private static int s_pointwiseFail;

        /// <summary>#2163 — the software double library (SoftDoubleCheck) against .NET Math on each
        /// backend: per function the worst distance in ulps over 20,000 random arguments, and how many
        /// lie past the stated bound; then the special values (SoftDoubleCheck.Specials). Exits 1 when
        /// any lies past its bound, a special value differs, or a backend with fp64 fails to run it.</summary>
        private static int Functions()
        {
            const int perFunction = 20000;
            int failures = 0;
            Console.WriteLine($"odegpuprobe functions: {perFunction:N0} random arguments per function, against .NET Math");
            void Try(string name, Func<IOdeTraceKernel?> make)
            {
                IOdeTraceKernel? k;
                try { k = make(); } catch (Exception ex) { Console.WriteLine($"  {name}: SKIP: {ex.Message}"); return; }
                if (k == null) { Console.WriteLine($"  {name}: SKIP: unavailable"); return; }
                using (k)
                {
                    if (!k.SupportsDouble) { Console.WriteLine($"  {name}: SKIP: no fp64  [{k.DeviceName}]"); return; }
                    k.Trace(new OdeJob { Family = SoftDoubleCheck.Family, FamilyParams = SoftDoubleCheck.ZeroRate, Count = 1, MaxSteps = 1,
                        Launches = (f, n, d) => { d[0] = 0; d[1] = 1; d[2] = 0; } });   // warm (compile)
                    var sw = Stopwatch.StartNew();
                    var reports = SoftDoubleCheck.Measure(k, perFunction, seed: 2163);
                    double ms = sw.Elapsed.TotalMilliseconds;
                    if (reports == null) { Console.WriteLine($"  {name}: FAIL: {k.LastError}"); failures++; return; }
                    Console.WriteLine($"  {name} ({ms:0} ms)  [{k.DeviceName}]");
                    var special = SoftDoubleCheck.SpecialMismatches(k);
                    if (special == null) { Console.WriteLine($"    special values FAIL: {k.LastError}"); failures++; }
                    else
                    {
                        Console.WriteLine($"    special values (±0, ±inf, NaN, ±1, subnormal, max; crossed for pow / atan2 / div): {special.Count} differ{(special.Count > 0 ? " FAIL" : "")}");
                        foreach (var line in special.Take(20)) Console.WriteLine($"      {line}");
                        if (special.Count > 0) failures++;
                    }
                    foreach (var r in reports)
                    {
                        bool fail = r.OverBound > 0;
                        if (fail) failures++;
                        Console.WriteLine($"    {r.Function,-6} max {r.MaxUlps,2} ulp (at {r.MaxAt:G6}); past the {SoftDoubleCheck.Bound(r.Function)} ulp bound: {r.OverBound}{(fail ? " FAIL" : "")}   [{SoftDoubleCheck.RangeText(r.Function)}]");
                    }
                }
            }
            Try("D3D11 hardware", () => OdeD3D11Kernel.TryCreateWithOwnDevice());
            Try("D3D11 WARP", () => OdeD3D11Kernel.TryCreateWithOwnDevice(warp: true));
            Try("Vulkan", () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext());
            return failures == 0 ? 0 : 1;
        }

        /// <summary>#2280 — a Dormand–Prince step whose stages hold NaN must be rejected, as the C# rejects
        /// it (GpuNanStepCheck): D3D11 hardware, WARP and Vulkan, fp32 then fp64, unrolled and stage-loop
        /// forms. Exits 1 when any backend accepts the NaN step or fails to run.</summary>
        private static int NanStep()
        {
            int failures = 0;
            Console.WriteLine("odegpuprobe nanstep: rate NaN past y = 1.5, launched at 1 with h = 1 (expect t 0.2, y 1.2)");
            void Try(string name, Func<IOdeTraceKernel?> make)
            {
                IOdeTraceKernel? k;
                try { k = make(); } catch (Exception ex) { Console.WriteLine($"  {name}: SKIP: {ex.Message}"); return; }
                if (k == null) { Console.WriteLine($"  {name}: SKIP: unavailable"); return; }
                using (k)
                {
                    Console.WriteLine($"  {name}  [{k.DeviceName}]");
                    var (lines, bad) = GpuNanStepCheck.CheckOde(k);
                    foreach (var line in lines) Console.WriteLine($"    {line}");
                    failures += bad;
                }
            }
            Try("D3D11 hardware", () => OdeD3D11Kernel.TryCreateWithOwnDevice());
            Try("D3D11 WARP", () => OdeD3D11Kernel.TryCreateWithOwnDevice(warp: true));
            Try("Vulkan", () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext());
            Console.WriteLine(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures})");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>#2049 part B — solid blocks (SolidBlockFill) on every preset of the basin families, colours
        /// made flat: the full render against the filled one on the CPU, or with the word gpu on the GPU
        /// (the preset's precision; single: fp32). Prints the filled share, both times and the pixels that
        /// differ (islands inside a tile, which the ring cannot see). Exits 1 when a
        /// GPU frame did not run on the GPU, or a pixel traced in both frames differs.</summary>
        private static int Solid(string[] words, HashSet<FractalType> types, string[] names, int w, int h)
        {
            bool gpu = words.Contains("gpu"), single = words.Contains("single");
            int failures = 0;
            if (gpu)   // the backends the app registers at start-up (this probe runs before it)
            {
                OdeTraceBackends.D3D11Factory ??= () => OdeD3D11Kernel.TryCreateWithOwnDevice();
                OdeTraceBackends.VulkanFactory ??= () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext();
            }
            Console.WriteLine($"odegpuprobe solid {w}x{h}: 16 x 16 tiles, flat colours");
            (uint[] Colour, double Ms, long Filled, string Where) Render(FractalRegion region, FractalParameters p, bool blocks, bool onGpu, int rw, int rh)
            {
                if (region.FractalType == FractalType.HenonHeilesBasins) p.HenonHeilesSolidBlocks = blocks; else p.PhysicsSolidBlocks = blocks;
                var fx = p.Lighting; fx.UseGpuRender = onGpu; p.Lighting = fx;
                if (single)
                    p.HenonHeilesGpuPrecision = p.ThreeBodyGpuPrecision = p.SpinBinGpuPrecision = p.MagBhGpuPrecision = p.UserSysGpuPrecision = BlackHoleGpuPrecision.Single;
                var mode = onGpu ? OdeGpuRoute.Mode.Gpu : OdeGpuRoute.Mode.Cpu;
                OdeGpuRoute.Shared = HenonHeilesCalculator.GpuSelection = UserSystemCalculator.GpuSelection = mode;
                var c = FracturingFog.Imaging.PosterRenderer.BuildCaptureCalculator(new FracturingFog.Imaging.PosterRequest
                {
                    FractalType = region.FractalType, Width = rw, Height = rh, CenterX = region.CenterX, CenterY = region.CenterY,
                    Zoom = region.Zoom, MaxIterations = 256, ColorMap = new HsvPalette(), FractalParameters = p,
                }, rw, rh)!;
                c.CenterX = region.CenterX; c.CenterY = region.CenterY; c.Zoom = region.Zoom;
                c.ColorMap = new HsvPalette();
                var sw = Stopwatch.StartNew();
                c.Calculate(default);
                double ms = sw.Elapsed.TotalMilliseconds;
                var route = (c as FracturingFog.Render.IGpuRouteSource)?.LastGpuRoute;
                bool ran = route?.State == FracturingFog.Render.GpuRouteState.Gpu;
                string where = !onGpu ? "" : ran ? "GPU" : $"CPU ({route?.Reason})";
                return (c.ColorBuffer, ms, ((ISolidBlockSource)c).LastSolidFilled, where);
            }
            foreach (var region in FractalRegionLibrary.Instance.BuiltIns.Where(r => types.Contains(r.FractalType) && (names.Length == 0 || names.Contains(r.Name))))
            {
                var p = new FractalParameters();
                region.ApplyFamilyParams(p);
                if (region.FractalType == FractalType.ThreeBodyBasins && p.ThreeBodyView == ThreeBodyView.LagrangeBasins && gpu) continue;   // CPU only
                if (gpu && region.FractalType is (FractalType.UserPotentialBasins or FractalType.UserHamiltonianBasins)) continue;   // CPU only
                PhysicsColouringCapabilities.MakeOutcomesFlat(region.FractalType, p);
                Render(region, p, true, gpu, 48, 32);   // warm up (JIT, shader)
                var full = Render(region, p, false, gpu, w, h);
                var solid = Render(region, p, true, gpu, w, h);
                // A miss must lie inside a tile whose ring is one colour in the full frame (an island
                // the ring cannot see); a pixel that was traced in both frames must agree.
                SolidBlockFill.FillUniform(w, h, i => (int)full.Colour[i], _ => true, (_, _) => { }, out var rest);
                var ring = SolidBlockFill.RingMask(w, h);
                int diff = 0, traced = 0;
                for (int i = 0; i < full.Colour.Length; i++)
                    if (full.Colour[i] != solid.Colour[i]) { diff++; if (ring[i] != 0 || rest[i] != 0) traced++; }
                int again = 0;
                if (gpu) { var second = Render(region, p, false, gpu, w, h); for (int i = 0; i < full.Colour.Length; i++) if (full.Colour[i] != second.Colour[i]) again++; }
                bool onCpu = gpu && (full.Where != "GPU" || solid.Where != "GPU"), fail = onCpu || traced > (gpu ? Math.Max(w * h / 10_000, 2 * again) : 0);
                if (fail) failures++;
                Console.WriteLine($"  {region.Name,-52} {(gpu ? "GPU" : "CPU")}  full {full.Ms,8:0} ms, solid {solid.Ms,8:0} ms ({full.Ms / Math.Max(1e-9, solid.Ms):0.00}x); filled {(double)solid.Filled / (w * h),6:P1}; differ {diff} px{(onCpu ? $"  FAIL: ran on {full.Where} / {solid.Where}" : traced > 0 ? $", {traced} of them traced{(fail ? "  FAIL" : "")}" : "")}{(gpu ? $"; full frame again: {again} px" : "")}");
            }
            return failures == 0 ? 0 : 1;
        }
    }
}
