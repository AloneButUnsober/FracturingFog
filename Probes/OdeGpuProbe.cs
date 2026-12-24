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
// #2149: --odegpuprobe chaos [W H] [vulkan] [d3d11] [warp] [family] [preset...] compares the chaos indicators
// (MEGNO, FLI, FTLE), CPU against GPU, in the same way (Chaos below).
// #2263: --odegpuprobe lagrangian [W H] [vulkan] [d3d11] [warp] [family] [preset...]: the same for the Lagrangian
// descriptor of the families that have one, arc length and p-norm, with the shader build times (Lagrangian below).
// #2235: --odegpuprobe fixed runs the fixed-step methods of a system text (FixedStepGpuCheck) on each backend.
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
            // #2149: the CPU's chaos values at (a, b), and at the tolerance x (1 + 1e-12).
            public Action<double, double, ChaosTrace>? Chaos, ChaosPerturbed;
            public Action<double, double, ChaosTrace>? ChaosFp32Tolerance;   // same, at the fp32 kernel's tolerance
        }

        /// <summary>#2149 — the jobs carry the variational equations.</summary>
        private static bool s_chaos;
        /// <summary>#2263 — the jobs measure the Lagrangian descriptor.</summary>
        private static LagrangianSettings? s_lagrangian;

        private static int s_w, s_h;

        private static Adapter? AdapterFor(FractalRegion region)
        {
            var p = new FractalParameters();
            region.Params!.ApplyTo(p);
            var p2 = new FractalParameters();
            region.Params!.ApplyTo(p2);
            var p4 = new FractalParameters();   // #2149: at the fp32 kernel's tolerance
            region.Params!.ApplyTo(p4);
            double Fp32(double tol) => Math.Max(tol, OdeTraceBackends.SingleMinRelTol);
            switch (region.FractalType)
            {
                case FractalType.HenonHeilesBasins:
                {
                    var scene = HenonHeilesScene.Build(p);
                    p2.HenonHeilesTolerance *= 1.0 + 1e-12;
                    p4.HenonHeilesTolerance = Fp32(p4.HenonHeilesTolerance);
                    var scene4 = HenonHeilesScene.Build(p4);
                    var scene2 = HenonHeilesScene.Build(p2);
                    return new Adapter
                    {
                        Launch = (a, b, s) => scene.LaunchState(a, b, s) && s[0] * s[0] + s[1] * s[1] <= 4.0,
                        CpuGate = (a, b) => { Span<double> s = stackalloc double[4]; return scene.Trace(a, b, s).Exit; },
                        CpuGatePerturbed = (a, b) => { Span<double> s = stackalloc double[4]; return scene2.Trace(a, b, s).Exit; },
                        Job = single => HenonHeilesGpu.Job(scene, single, s_chaos, s_lagrangian),
                        Chaos = (a, b, c) => { Span<double> s = stackalloc double[4]; scene.Trace(a, b, s, c); },
                        ChaosPerturbed = (a, b, c) => { Span<double> s = stackalloc double[4]; scene2.Trace(a, b, s, c); },
                        ChaosFp32Tolerance = (a, b, c) => { Span<double> s = stackalloc double[4]; scene4.Trace(a, b, s, c); },
                        GpuGate = (r, i) => HenonHeilesGpu.OutcomeOf(r, i).Exit,
                        PlaneAt = (x, y, cx, cy, z) => HenonHeilesCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z),
                    };
                }
                case FractalType.ThreeBodyBasins:
                {
                    if (p.ThreeBodyView == ThreeBodyView.LagrangeBasins) return null;   // a Newton map, CPU only
                    var scene = ThreeBodyScene.Build(p);
                    p2.ThreeBodyTolerance *= 1.0 + 1e-12;
                    p4.ThreeBodyTolerance = Fp32(p4.ThreeBodyTolerance);
                    var scene4 = ThreeBodyScene.Build(p4);
                    var scene2 = ThreeBodyScene.Build(p2);
                    double e2 = scene.EscapeRadius * scene.EscapeRadius;
                    return new Adapter
                    {
                        Launch = (a, b, s) => scene.LaunchState(a, b, s) && a * a + b * b <= e2,
                        CpuGate = (a, b) => { Span<double> s = stackalloc double[4]; return scene.Trace(a, b, s).Gate; },
                        CpuGatePerturbed = (a, b) => { Span<double> s = stackalloc double[4]; return scene2.Trace(a, b, s).Gate; },
                        Job = single => ThreeBodyGpu.Job(scene, single, s_chaos, s_lagrangian),
                        Chaos = (a, b, c) => { Span<double> s = stackalloc double[4]; scene.Trace(a, b, s, c); },
                        ChaosPerturbed = (a, b, c) => { Span<double> s = stackalloc double[4]; scene2.Trace(a, b, s, c); },
                        ChaosFp32Tolerance = (a, b, c) => { Span<double> s = stackalloc double[4]; scene4.Trace(a, b, s, c); },
                        GpuGate = (r, i) => ThreeBodyGpu.OutcomeOf(r, i).Gate,
                        PlaneAt = (x, y, cx, cy, z) => ThreeBodyCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z),
                    };
                }
                case FractalType.SpinningBinaryBasins:
                {
                    var scene = SpinningBinaryScene.Build(p);
                    p2.SpinBinTolerance *= 1.0 + 1e-12;
                    p4.SpinBinTolerance = Fp32(p4.SpinBinTolerance);
                    var scene4 = SpinningBinaryScene.Build(p4);
                    var scene2 = SpinningBinaryScene.Build(p2);
                    return new Adapter
                    {
                        Launch = (a, b, s) => { scene.LaunchState(a, b, s); return true; },
                        CpuGate = (a, b) => { Span<double> s = stackalloc double[SpinningBinarySystem.StateSize]; return scene.Trace(a, b, s).Gate; },
                        CpuGatePerturbed = (a, b) => { Span<double> s = stackalloc double[SpinningBinarySystem.StateSize]; return scene2.Trace(a, b, s).Gate; },
                        Job = single => SpinningBinaryGpu.Job(scene, single, s_chaos),
                        Chaos = (a, b, c) => { Span<double> s = stackalloc double[SpinningBinarySystem.StateSize]; scene.Trace(a, b, s, c); },
                        ChaosPerturbed = (a, b, c) => { Span<double> s = stackalloc double[SpinningBinarySystem.StateSize]; scene2.Trace(a, b, s, c); },
                        ChaosFp32Tolerance = (a, b, c) => { Span<double> s = stackalloc double[SpinningBinarySystem.StateSize]; scene4.Trace(a, b, s, c); },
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
                    p4.UserSysTolerance = Fp32(p4.UserSysTolerance);
                    var scene4 = UserSystemScene.Build(p4);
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
                        Job = single => UserSystemGpu.Job(scene, single, out string? why, s_chaos, s_lagrangian) ?? throw new InvalidOperationException(why),
                        Chaos = scene.Tangent == null ? null : (a, b, c) => { Span<double> s = stackalloc double[16]; scene.Trace(a, b, s, c); },
                        // A map takes no tolerance: its launch moves instead, which its rounding does as well.
                        ChaosPerturbed = (a, b, c) =>
                        {
                            Span<double> s = stackalloc double[16];
                            if (scene.Model.IsMap) scene.Trace(a * (1 + 1e-12), b * (1 + 1e-12), s, c); else scene2.Trace(a, b, s, c);
                        },
                        ChaosFp32Tolerance = (a, b, c) =>
                        {
                            Span<double> s = stackalloc double[16];
                            if (scene.Model.IsMap) scene.Trace(a * (1 + 1e-7), b * (1 + 1e-7), s, c); else scene4.Trace(a, b, s, c);
                        },
                        GpuGate = (r, i) => Code(UserSystemGpu.OutcomeOf(scene, r, i)),
                        PlaneAt = (x, y, cx, cy, z) => UserSystemCalculator.PlaneAt(x + 0.5, y + 0.5, s_w, s_h, cx, cy, z),
                    };
                }
                case FractalType.MagnetisedBlackHole:
                {
                    var scene = MagnetisedBhScene.Build(p);
                    p2.MagBhTolerance *= 1.0 + 1e-12;
                    p4.MagBhTolerance = Fp32(p4.MagBhTolerance);
                    var scene4 = MagnetisedBhScene.Build(p4);
                    var scene2 = MagnetisedBhScene.Build(p2);
                    return new Adapter
                    {
                        Launch = (a, c, s) => MagnetisedBhGpu.Launch(scene, a, c, s),
                        CpuGate = (a, c) => { Span<double> s = stackalloc double[MagnetisedBhGpu.StateSize]; return scene.Trace(a, c, s).Gate; },
                        CpuGatePerturbed = (a, c) => { Span<double> s = stackalloc double[MagnetisedBhGpu.StateSize]; return scene2.Trace(a, c, s).Gate; },
                        Job = single => MagnetisedBhGpu.Job(scene, single, s_chaos),
                        Chaos = (a, b, c) => { Span<double> s = stackalloc double[MagnetisedBhGpu.StateSize]; scene.Trace(a, b, s, c); },
                        ChaosPerturbed = (a, b, c) => { Span<double> s = stackalloc double[MagnetisedBhGpu.StateSize]; scene2.Trace(a, b, s, c); },
                        ChaosFp32Tolerance = (a, b, c) => { Span<double> s = stackalloc double[MagnetisedBhGpu.StateSize]; scene4.Trace(a, b, s, c); },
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
                        Job = _ => MixmasterGpu.Job(scene, s_chaos),   // double only
                        Chaos = (a, b, c) => { Span<double> s = stackalloc double[MixmasterGpu.StateSize]; scene.Trace(a, b, s, c); },
                        ChaosPerturbed = (a, b, c) => { Span<double> s = stackalloc double[MixmasterGpu.StateSize]; scene2.Trace(a, b, s, c); },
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
                    int Cpu(BhRingScene sc, double r, double ur, ChaosTrace? c = null)
                    {
                        Span<double> s = stackalloc double[BlackHoleRingGpu.StateSize];
                        if (!LaunchAt(r, ur, s)) return -2;
                        var sys = sc.System(sc.FateTime);
                        var settings = sc.Settings;
                        c?.Begin(sc.Tangent, s);
                        ChaosIntegrator.Trace(ref sys, s, in settings, c);
                        return sys.Gate;
                    }
                    return new Adapter
                    {
                        Launch = (r, ur, s) => LaunchAt(r, ur, s),
                        CpuGate = (r, ur) => Cpu(scene, r, ur),
                        CpuGatePerturbed = (r, ur) => Cpu(scene2, r, ur),
                        Job = _ => BlackHoleRingGpu.Job(scene, s_chaos),
                        Chaos = (r, ur, c) => Cpu(scene, r, ur, c),
                        ChaosPerturbed = (r, ur, c) => Cpu(scene2, r, ur, c),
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
            if (words.Contains("fixed")) return Fixed();   // #2235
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
            if (words.Contains("chaos")) return Chaos(wantTypes, names.Where(x => x is not ("chaos" or "vulkan" or "d3d11" or "warp")).ToArray(), words, w, h);
            if (words.Contains("lagrangian")) return Lagrangian(wantTypes, names.Where(x => x is not ("lagrangian" or "vulkan" or "d3d11" or "warp")).ToArray(), words, w, h);
            if (words.Contains("passes")) return Passes(wantTypes, names.Where(x => x is not ("passes" or "vulkan" or "d3d11" or "warp" or "tangent" or "plain")).ToArray(), words, w, h);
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

        /// <summary>#2235 — the fixed-step methods of a system text, launch by launch against the CPU (FixedStepGpuCheck).</summary>
        private static int Fixed()
        {
            int failures = 0;
            Console.WriteLine("odegpuprobe fixed: the same steps as the CPU integrator takes");
            void Try(string name, Func<IOdeTraceKernel?> make)
            {
                IOdeTraceKernel? k;
                try { k = make(); } catch (Exception ex) { Console.WriteLine($"  {name}: SKIP: {ex.Message}"); return; }
                if (k == null) { Console.WriteLine($"  {name}: SKIP: unavailable"); return; }
                using (k)
                {
                    Console.WriteLine($"  {name}  [{k.DeviceName}]");
                    foreach (bool single in new[] { true, false })
                    {
                        if (!single && !k.SupportsDouble) { Console.WriteLine("    fp64: SKIP: no doubles"); continue; }
                        var (lines, bad) = FixedStepGpuCheck.Check(k, single);
                        foreach (var line in lines) Console.WriteLine($"    {line}");
                        failures += bad;
                    }
                }
            }
            Try("D3D11 hardware", () => OdeD3D11Kernel.TryCreateWithOwnDevice());
            Try("D3D11 WARP", () => OdeD3D11Kernel.TryCreateWithOwnDevice(warp: true));
            Try("Vulkan", () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext());
            Console.WriteLine(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures})");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>#2263 — the Lagrangian descriptor over a window of 10, forward and backward, CPU against GPU: the
        /// launches whose colour position, 240 ln(1 + M) palette units, is more than 0.1 (fp32: 2.5) off the CPU's, with
        /// the CPU's own count when its tolerance moves by 1e-12 (fp32: at that kernel's tolerance, its state rounded).
        /// Fails when a backend has more than max(1 in 1,000, twice that). Also the build time of the two kernels
        /// and the frame's time beside the plain kernel's.</summary>
        private static int Lagrangian(HashSet<FractalType> types, string[] names, string[] words, int w, int h)
        {
            int failures = 0;
            bool all = !words.Contains("vulkan") && !words.Contains("d3d11") && !words.Contains("warp");
            Console.WriteLine($"odegpuprobe lagrangian {w}x{h}");
            var kernels = new List<(string Name, IOdeTraceKernel Kernel)>();
            void Open(string name, string word, Func<IOdeTraceKernel?> make)
            {
                if (!all && !words.Contains(word)) return;
                try { if (make() is { } k) { kernels.Add((name, k)); return; } } catch (Exception ex) { Console.WriteLine($"  {name}: SKIP: {ex.Message}"); return; }
                Console.WriteLine($"  {name}: SKIP: unavailable");
            }
            Open("D3D11 hardware", "d3d11", () => OdeD3D11Kernel.TryCreateWithOwnDevice());
            Open("D3D11 WARP", "warp", () => OdeD3D11Kernel.TryCreateWithOwnDevice(warp: true));
            Open("Vulkan", "vulkan", () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext());
            foreach (var region in FractalRegionLibrary.Instance.BuiltIns)
            {
                if (!types.Contains(region.FractalType) || (names.Length > 0 && !names.Contains(region.Name))
                    || region.FractalType is not (FractalType.HenonHeilesBasins or FractalType.ThreeBodyBasins or FractalType.UserSystemBasins)) continue;
                var ad = AdapterFor(region);
                if (ad?.Chaos == null) { Console.WriteLine($"  {region.Name}: not an ODE view, or no GPU form (skipped)"); continue; }
                (double, double) View(int idx) => ad.PlaneAt(idx % w, idx / w, region.CenterX, region.CenterY, region.Zoom);
                var probe = new double[16];
                var items = Enumerable.Range(0, w * h).Where(i => { var (a, b) = View(i); return ad.Launch(a, b, probe); }).ToList();
                foreach (double power in new[] { 0.0, 0.5 })
                {
                    var settings = new LagrangianSettings(10, power, true);
                    (double F, double B)[] Cpu(Action<double, double, ChaosTrace> trace, bool rounded = false)
                    {
                        var m = new (double, double)[items.Count];
                        Parallel.For(0, items.Count, n =>
                        {
                            var (a, b) = View(items[n]);
                            var c = new ChaosTrace { SingleState = rounded }.WantLagrangian(settings, tangent: false);
                            trace(a, b, c);
                            m[n] = (c.Values.LagrangianForward, c.Values.LagrangianBackward);
                        });
                        return m;
                    }
                    static double Off(double a, double b) => double.IsNaN(a) && double.IsNaN(b) ? 0 : LagrangianColours.PaletteUnits * Math.Abs(Math.Log(1 + a) - Math.Log(1 + b));
                    static double[] Offs((double F, double B)[] a, (double F, double B)[] b) => a.Zip(b, (x, y) => Math.Max(Off(x.F, y.F), Off(x.B, y.B))).ToArray();
                    static int Over(double[] off, double limit) => off.Count(o => !(o <= limit));
                    var sw = Stopwatch.StartNew();
                    var cpu = Cpu(ad.Chaos);
                    double cpuMs = sw.Elapsed.TotalMilliseconds;
                    int floor = Over(Offs(cpu, Cpu(ad.ChaosPerturbed!)), 0.1), floor32 = Over(Offs(cpu, Cpu(ad.ChaosFp32Tolerance ?? ad.Chaos, true)), 2.5);
                    Console.WriteLine($"  {region.Name}, {(power == 0 ? "arc length" : $"p {power}")}: {items.Count:N0} traced; CPU {cpuMs:0} ms; floor {floor}, at the fp32 kernel's tolerance and state {floor32}");
                    foreach (var (name, kernel) in kernels)
                        foreach (bool single in new[] { true, false })
                        {
                            string label = $"{name} {(single ? "fp32" : "fp64")}";
                            if (!single && !kernel.SupportsDouble) continue;
                            var plain = ad.Job(single);
                            int dim = plain.Family.Dimension;
                            void Launches(int first, int n, double[] dst)
                            {
                                var s = new double[16];
                                for (int i = 0; i < n; i++) { var (a, b) = View(items[first + i]); ad.Launch(a, b, s); Array.Copy(s, 0, dst, i * dim, dim); }
                            }
                            s_lagrangian = settings;
                            var job = ad.Job(single);
                            s_lagrangian = null;
                            if (single && job.DoubleOnly) { Console.WriteLine($"    {label,-20} SKIP: double only"); continue; }
                            double Ms(Action run) { var t = Stopwatch.StartNew(); run(); return t.Elapsed.TotalMilliseconds; }
                            kernel.Prepare(plain.Family, single);
                            double b1 = Ms(() => kernel.Prepare(job.Family, single)), b2 = job.Past == null ? 0 : Ms(() => kernel.Prepare(job.Past.Family, single));
                            OdeResult? r = null;
                            double plainMs = Ms(() => plain.Trace(kernel, items.Count, Launches, single)), ms = Ms(() => r = job.Trace(kernel, items.Count, Launches, single));
                            if (r == null) { Console.WriteLine($"    {label,-20} FAIL: {kernel.LastError}"); failures++; continue; }
                            var gpu = Enumerable.Range(0, items.Count).Select(i => (r.ChaosOf(i)!.Value.LagrangianForward, r.ChaosOf(i)!.Value.LagrangianBackward)).ToArray();
                            var off = Offs(cpu, gpu);
                            int bad = Over(off, single ? 2.5 : 0.1), allowed = Math.Max(items.Count / 1000, 2 * (single ? Math.Max(floor, floor32) : floor));
                            bool ok = bad <= allowed;
                            if (!ok) failures++;
                            Console.WriteLine($"    {label,-20} {(ok ? "ok  " : "FAIL")} {bad} off (allowed {allowed}), median {off.OrderBy(o => o).ElementAt(off.Length / 2):g2} units; built in {b1 / 1000:0.0} + {b2 / 1000:0.0} s; {ms:0} ms (plain kernel {plainMs:0} ms)");
                        }
                }
            }
            foreach (var (_, k) in kernels) k.Dispose();
            Console.WriteLine(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures})");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>#2149 — the chaos indicators, CPU against GPU: on every preset, the pixels whose MEGNO, FLI
        /// or FTLE sits more than one 8-bit colour step away on its scale (ChaosColours.Position), or whose
        /// steps or fate differ, and the same count for the CPU against itself at the tolerance x (1 + 1e-12).
        /// Interior pixels (all 8 neighbours share the CPU's fate) follow #2049's rule in fp64: at most
        /// max(1 in 10,000, twice the floor). In fp32 the floor is the CPU's own change at that kernel's looser
        /// tolerance: a launch that leaves is recorded at the end of its last step, and longer steps end later. Also the plain kernel's time, and the
        /// largest difference over the pixels whose floor is clean.</summary>
        private static int Chaos(HashSet<FractalType> types, string[] names, string[] words, int w, int h)
        {
            int failures = 0;
            bool all = !words.Contains("vulkan") && !words.Contains("d3d11") && !words.Contains("warp");
            Console.WriteLine($"odegpuprobe chaos {w}x{h}");
            foreach (var region in FractalRegionLibrary.Instance.BuiltIns.Where(r => types.Contains(r.FractalType) && (names.Length == 0 || names.Contains(r.Name))))
            {
                s_chaos = false;
                var ad = AdapterFor(region);
                if (ad?.Chaos == null) { Console.WriteLine($"  {region.Name}: not an ODE view, or no GPU form (skipped)"); continue; }
                (double, double) View(int idx) => ad.PlaneAt(idx % w, idx / w, region.CenterX, region.CenterY, region.Zoom);
                var state = new double[16];
                var fate = new int[w * h];
                var items = new List<int>();
                for (int i = 0; i < w * h; i++)
                {
                    var (a, b) = View(i);
                    if (ad.Launch(a, b, state)) items.Add(i); else fate[i] = -2;
                }
                double[] Places(in ChaosValues v) => new[]
                {
                    ChaosColours.Position(ChaosIndicator.Megno, v.Megno), ChaosColours.Position(ChaosIndicator.Fli, v.Fli),
                    ChaosColours.Position(ChaosIndicator.Ftle, v.Ftle),
                };
                double Off(double[] a, double[] b) => Math.Max(Math.Abs(a[0] - b[0]), Math.Max(Math.Abs(a[1] - b[1]), Math.Abs(a[2] - b[2])));
                const double step = 1.0 / 255;
                Parallel.For(0, items.Count, k => { var (a, b) = View(items[k]); fate[items[k]] = ad.CpuGate(a, b); });
                bool Interior(int i)
                {
                    int x = i % w, y = i / w;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int xx = x + dx, yy = y + dy;
                            if (xx < 0 || yy < 0 || xx >= w || yy >= h || fate[yy * w + xx] != fate[i]) return false;
                        }
                    return true;
                }
                var cpu = new double[items.Count][];
                var floor = new double[items.Count];
                var plainMs = Stopwatch.StartNew();
                Parallel.For(0, items.Count, k => { var (a, b) = View(items[k]); ad.CpuGate(a, b); });
                double plain = plainMs.Elapsed.TotalMilliseconds;
                var sw = Stopwatch.StartNew();
                Parallel.For(0, items.Count, k => { var (a, b) = View(items[k]); var c = ChaosTrace.ForThread; ad.Chaos(a, b, c); cpu[k] = Places(c.Values); });
                double cpuMs = sw.Elapsed.TotalMilliseconds;
                Parallel.For(0, items.Count, k => { var (a, b) = View(items[k]); var c = ChaosTrace.ForThread; ad.ChaosPerturbed!(a, b, c); floor[k] = Off(cpu[k], Places(c.Values)); });
                int interior = 0, floorIn = 0, floor32 = 0;
                var loose = new double[items.Count];
                if (ad.ChaosFp32Tolerance is { } at32)
                    Parallel.For(0, items.Count, k => { var (a, b) = View(items[k]); var c = ChaosTrace.ForThread; c.SingleState = true; at32(a, b, c); c.SingleState = false; loose[k] = Off(cpu[k], Places(c.Values)); });
                for (int k = 0; k < items.Count; k++) if (Interior(items[k])) { interior++; if (floor[k] > step) floorIn++; if (loose[k] > step) floor32++; }
                int allowed = Math.Max((int)Math.Floor(MaxInteriorShare * interior), 2 * floorIn), allowed32 = Math.Max(allowed, 2 * floor32);
                Console.WriteLine($"  {region.Name}: {items.Count:N0} traced ({interior:N0} interior); CPU {plain:0} ms plain, {cpuMs:0} ms with the indicators; floor {floorIn} interior (allowed {allowed}), at the fp32 kernel's tolerance and state {floor32} (allowed {allowed32})");
                void Try(string name, Func<IOdeTraceKernel?> make)
                {
                    IOdeTraceKernel? kernel;
                    try { kernel = make(); } catch (Exception ex) { Console.WriteLine($"    {name}: SKIP: {ex.Message}"); return; }
                    if (kernel == null) { Console.WriteLine($"    {name}: SKIP: unavailable"); return; }
                    using (kernel)
                        foreach (bool single in new[] { true, false })
                        {
                            string label = $"{name} {(single ? "fp32" : "fp64")}";
                            if (!single && !kernel.SupportsDouble) { Console.WriteLine($"    {label,-22} SKIP: no fp64"); continue; }
                            OdeResult? Trace(bool chaos, out double ms, out double build)
                            {
                                s_chaos = chaos;
                                var t = ad.Job(single);
                                s_chaos = false;
                                ms = build = 0;
                                if (single && t.DoubleOnly) return null;
                                var bw = Stopwatch.StartNew();
                                kernel.Prepare(t.Family, single);
                                build = bw.Elapsed.TotalMilliseconds;
                                var tw = Stopwatch.StartNew();
                                var res = kernel.Trace(new OdeJob
                                {
                                    Family = t.Family, FamilyParams = t.FamilyParams, RelTol = t.RelTol, AbsTol = t.AbsTol,
                                    InitialStep = t.InitialStep, MaxSteps = t.MaxSteps, Count = items.Count, Single = single,
                                    Launches = (first, n, dst) =>
                                    {
                                        int dim = t.Family.Dimension;
                                        var s = new double[16];
                                        for (int i = 0; i < n; i++) { var (a, b) = View(items[first + i]); ad.Launch(a, b, s); Array.Copy(s, 0, dst, i * dim, dim); }
                                    },
                                });
                                ms = tw.Elapsed.TotalMilliseconds;
                                return res;
                            }
                            var p = Trace(false, out double pMs, out _);
                            double longPlain = kernel.LongestPassMs;
                            var r = Trace(true, out double ms, out double build);
                            if (r == null && p == null) { Console.WriteLine($"    {label,-22} SKIP: double only"); continue; }
                            if (r?.Chaos == null || p == null) { Console.WriteLine($"    {label,-22} FAIL: {kernel.LastError}"); failures++; continue; }
                            int bad = 0, moved = 0; double worst = 0;
                            for (int k = 0; k < items.Count; k++)
                            {
                                if (p.Steps[k] != r.Steps[k] || p.Fate[k] != r.Fate[k] || p.Body[k] != r.Body[k]) moved++;
                                double off = Off(Places(r.Chaos[k]), cpu[k]);
                                if (Interior(items[k]) && !(off <= step)) bad++;
                                if (floor[k] < step / 16) worst = Math.Max(worst, off);
                            }
                            bool fail = bad > (single ? allowed32 : allowed), longPass = !name.Contains("WARP") && kernel.LongestPassMs > MaxPassMs;
                            if (fail || longPass) failures++;
                            if (fail)   // a few of the launches that differ, spread over the frame
                            {
                                var off = Enumerable.Range(0, items.Count).Where(k => Interior(items[k]) && !(Off(Places(r.Chaos[k]), cpu[k]) <= step)).ToArray();
                                for (int n = 0; n < Math.Min(6, off.Length); n++)
                                {
                                    int k = off[n * off.Length / Math.Min(6, off.Length)];
                                    var c = ChaosTrace.ForThread;
                                    var (a, b) = View(items[k]);
                                    ad.Chaos(a, b, c);
                                    var (g, v) = (r.Chaos[k], c.Values);
                                    Console.WriteLine($"      ({a:G6}, {b:G6}) fate {r.Fate[k]}, steps {r.Steps[k]}: MEGNO {g.Megno:G6} (CPU {v.Megno:G6}), FLI {g.Fli:G6} ({v.Fli:G6}), FTLE {g.Ftle:G5} ({v.Ftle:G5})");
                                }
                            }
                            Console.WriteLine($"    {label,-22} {ms,8:0} ms ({pMs:0} plain), built in {build / 1000:0.0} s; {bad} interior off{(fail ? " FAIL" : "")}, worst {worst:E1} where the floor is clean; {moved} orbits differ from the plain kernel's; longest pass {kernel.LongestPassMs:0} ms ({longPlain:0} plain){(longPass ? " FAIL (TDR risk)" : "")}  [{kernel.DeviceName}]");
                        }
                }
                if (all || words.Contains("d3d11")) Try("D3D11", () => OdeD3D11Kernel.TryCreateWithOwnDevice());
                if (words.Contains("warp")) Try("WARP", () => OdeD3D11Kernel.TryCreateWithOwnDevice(warp: true));
                if (all || words.Contains("vulkan")) Try("Vulkan", () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext());
            }
            Console.WriteLine(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures})");
            return failures == 0 ? 0 : 1;
        }

        /// <summary>#2350 — where the passes interrupt a trajectory must not show: one job per preset, traced with
        /// different fixed step budgets, compared bit for bit (fate, steps, time, final state, channels, chaos
        /// values), in fp32 and fp64, with the plain kernel and the #2149 tangent one ("plain" / "tangent": only that).</summary>
        private static int Passes(HashSet<FractalType> types, string[] names, string[] words, int w, int h)
        {
            int[] budgets = { 0, 64, 7 };   // 0: steered by pass time, as every render. No large fixed one: 1500 of the slowest kernel passes the GPU timeout
            int failures = 0;
            bool all = !words.Contains("vulkan") && !words.Contains("d3d11") && !words.Contains("warp");
            Console.WriteLine($"odegpuprobe passes {w}x{h}: steered budgets, then {string.Join(" and ", budgets.Skip(1))}");
            var kernels = new List<(string Name, IOdeTraceKernel K)>();
            void Open(string name, Func<IOdeTraceKernel?> make)
            {
                try { if (make() is { } k) { kernels.Add((name, k)); return; } } catch (Exception ex) { Console.WriteLine($"  {name}: {ex.Message}"); }
                Console.WriteLine($"  {name}: SKIP: unavailable");
            }
            if (all || words.Contains("d3d11")) Open("D3D11", () => OdeD3D11Kernel.TryCreateWithOwnDevice());
            if (words.Contains("warp")) Open("WARP", () => OdeD3D11Kernel.TryCreateWithOwnDevice(warp: true));
            if (all || words.Contains("vulkan")) Open("Vulkan", () => FracturingFog.Rendering.Vulkan.OdeVulkanKernel.TryCreateWithOwnContext());
            foreach (var region in FractalRegionLibrary.Instance.BuiltIns.Where(r => types.Contains(r.FractalType) && (names.Length == 0 || names.Contains(r.Name))))
            {
                s_chaos = false;
                var ad = AdapterFor(region);
                if (ad == null) continue;
                (double, double) View(int idx) => ad.PlaneAt(idx % w, idx / w, region.CenterX, region.CenterY, region.Zoom);
                var state = new double[16];
                var items = Enumerable.Range(0, w * h).Where(i => { var (a, b) = View(i); return ad.Launch(a, b, state); }).ToArray();
                Console.WriteLine($"  {region.Name}: {items.Length:N0} traced");
                foreach (var (name, k) in kernels)
                    foreach (bool chaos in new[] { false, true })
                        foreach (bool single in new[] { true, false })
                        {
                            if (chaos ? ad.Chaos == null || words.Contains("plain") : words.Contains("tangent")) continue;
                            s_chaos = chaos;
                            var t = ad.Job(single);
                            s_chaos = false;
                            if (single ? t.DoubleOnly : !k.SupportsDouble) continue;
                            var runs = new OdeResult?[budgets.Length];
                            var ms = new double[budgets.Length];
                            for (int n = 0; n < budgets.Length; n++)
                            {
                                k.Prepare(t.Family, single);
                                var sw = Stopwatch.StartNew();
                                runs[n] = k.Trace(new OdeJob
                                {
                                    Family = t.Family, FamilyParams = t.FamilyParams, RelTol = t.RelTol, AbsTol = t.AbsTol,
                                    InitialStep = t.InitialStep, MaxSteps = t.MaxSteps, Count = items.Length, Single = single, FixedPassBudget = budgets[n],
                                    Launches = (first, count, dst) =>
                                    {
                                        var s = new double[16];
                                        for (int i = 0; i < count; i++) { var (a, b) = View(items[first + i]); ad.Launch(a, b, s); Array.Copy(s, 0, dst, i * t.Family.Dimension, t.Family.Dimension); }
                                    },
                                });
                                ms[n] = sw.Elapsed.TotalMilliseconds;
                            }
                            string label = $"{name} {(single ? "fp32" : "fp64")}{(chaos ? " tangent" : "")}";
                            if (runs.Any(r => r == null)) { Console.WriteLine($"    {label,-22} FAIL: {k.LastError}"); failures++; continue; }
                            int[] off = new int[budgets.Length], fates = new int[budgets.Length];
                            for (int n = 1; n < budgets.Length; n++)
                                for (int i = 0; i < items.Length; i++)
                                {
                                    if (!SameBits(runs[0]!, runs[n]!, i, t.Family)) off[n]++;
                                    if ((runs[0]!.Fate[i], runs[0]!.Body[i]) != (runs[n]!.Fate[i], runs[n]!.Body[i])) fates[n]++;
                                }
                            bool bad = off.Any(x => x > 0);
                            if (bad) failures++;
                            Console.WriteLine($"    {label,-22} {string.Join("; ", Enumerable.Range(1, budgets.Length - 1).Select(n => $"budget {budgets[n]}: {off[n]} launches differ ({fates[n]} fates)"))}{(bad ? " FAIL" : "")}; {string.Join(" / ", ms.Select(x => x.ToString("0")))} ms; most steps {runs[0]!.Steps.Max():N0}");
                        }
            }
            foreach (var (_, k) in kernels) k.Dispose();
            Console.WriteLine(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures})");
            return failures == 0 ? 0 : 1;
        }

        private static bool SameBits(OdeResult a, OdeResult b, int i, OdeFamily f)
        {
            static bool Eq(double x, double y) => BitConverter.DoubleToInt64Bits(x) == BitConverter.DoubleToInt64Bits(y);
            if (a.Fate[i] != b.Fate[i] || a.Body[i] != b.Body[i] || a.Steps[i] != b.Steps[i] || !Eq(a.T[i], b.T[i])) return false;
            for (int k = 0; k < f.Dimension; k++) if (!Eq(a.Final[i * f.Dimension + k], b.Final[i * f.Dimension + k])) return false;
            for (int k = 0; k < f.Channels; k++) if (!Eq(a.Channels[i * f.Channels + k], b.Channels[i * f.Channels + k])) return false;
            return a.Chaos == null || (Eq(a.Chaos[i].Megno, b.Chaos![i].Megno) && Eq(a.Chaos[i].Fli, b.Chaos[i].Fli) && Eq(a.Chaos[i].Ftle, b.Chaos[i].Ftle));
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
