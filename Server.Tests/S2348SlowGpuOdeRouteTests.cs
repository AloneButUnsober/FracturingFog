// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2348 — the ODE GPU route on GPUs with slow doubles. Measured on a GT 710 before the fix: a Black
// Hole + Ring frame of 240 x 150 (35,250 trajectories, fp64) took 492 s against 11.6 s on the CPU, with
// one dispatch of 2.34 s at the budget's floor of 16 attempts (Windows resets a device after ~2 s), and
// Auto ran all of it before it timed the CPU. Independent checks (no GPU: a kernel that only waits, and
// the pass times of a model GPU):
//   • a GPU that takes longer than the CPU would is stopped, the frame is the CPU's, the route says CPU
//     faster, and the next frame does not try the GPU again; a forced GPU and an explicit live Single
//     are never stopped;
//   • the shader is built before the timed trace;
//   • replaying the measured cost, frame by frame: no pass past half the GPU timeout from the first
//     chunk on, where a full chunk at the floor would take seconds;
//   • a fast GPU reaches full chunks within its first four, and a chunk that ends in one pass grows too;
//   • tail passes teach no chunk size.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using FracturingFog;
using FracturingFog.Calculators.Gpu;
using FracturingFog.Models;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Scattering;
using Xunit;

namespace FracturingFog.Server.Tests;

[Collection(OdeGpuBackendsCollection.Name)]
public sealed class S2348SlowGpuOdeRouteTests
{
    private const double Target = 100, TdrMs = 2000;
    private const int Chunk = OdeTraceBackends.ChunkItems;

    // ── Auto gives up on a slow GPU ───────────────────────────────────────

    /// <summary>A GPU that never finishes: it returns only when it is stopped (or after <see cref="FinishMs"/>).</summary>
    private sealed class SlowKernel : IOdeTraceKernel
    {
        public readonly List<string> Calls = new();
        public int FinishMs = 60_000;
        public string Backend => "Vulkan";
        public string DeviceName => "slow doubles";
        public string LastError => "";
        public bool SupportsDouble => true;
        public void Dispose() { }
        public void Prepare(OdeFamily family, bool single) => Calls.Add("prepare " + family.Key + (single ? " fp32" : " fp64"));
        public OdeResult? Trace(OdeJob job, CancellationToken ct = default)
        {
            Calls.Add("trace " + job.Family.Key + (job.Single ? " fp32" : " fp64"));
            if (ct.WaitHandle.WaitOne(FinishMs)) return null;
            var r = new OdeResult(job.Count, job.Family.Dimension, job.Family.Channels);
            Array.Fill(r.Fate, (int)ScatterFate.Undecided);
            return r;
        }
    }

    private static void On(SlowKernel k, OdeGpuRoute.Mode mode, Action run)
    {
        var before = OdeTraceBackends.VulkanFactory;
        var selection = HenonHeilesCalculator.GpuSelection;
        try
        {
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.VulkanFactory = () => k;
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Vulkan;
            HenonHeilesCalculator.GpuSelection = mode;
            run();
        }
        finally
        {
            HenonHeilesCalculator.GpuSelection = selection;
            OdeTraceBackends.Selection = OdeTraceBackends.Choice.Auto;
            OdeTraceBackends.ResetForTests();
            OdeTraceBackends.VulkanFactory = before;
        }
    }

    private static HenonHeilesCalculator Hh(bool gpu, bool solid = false)
    {
        var p = new FractalParameters { HenonHeilesSolidBlocks = solid };
        if (solid) PhysicsColouringCapabilities.MakeOutcomesFlat(FractalType.HenonHeilesBasins, p);
        var fx = p.Lighting; fx.UseGpuRender = gpu; p.Lighting = fx;
        return new HenonHeilesCalculator(64, 48) { ColorMap = new HsvPalette(), FractalParameters = p };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Auto_Stops_A_Gpu_Slower_Than_The_Cpu_And_Does_Not_Try_It_Again(bool solid)
    {
        var ct = TestContext.Current.CancellationToken;
        var cpu = Hh(gpu: false, solid);
        cpu.Calculate(ct);
        var k = new SlowKernel();
        On(k, OdeGpuRoute.Mode.Auto, () =>
        {
            var c = Hh(gpu: true, solid);
            var sw = Stopwatch.StartNew();
            c.Calculate(ct);
            Assert.True(sw.ElapsedMilliseconds < k.FinishMs / 4, $"{sw.ElapsedMilliseconds} ms");
            string key = HenonHeilesGpu.Family.Key + " fp64";
            Assert.Equal(new[] { "prepare " + key, "trace " + key }, k.Calls);   // built, then timed
            Assert.Null(c.LastGpuBackend);
            Assert.Equal("CPU faster", c.LastGpuRoute.Reason);
            Assert.Contains("vs GPU over ", c.LastGpuRoute.Detail);
            Assert.True(c.LastGpuMeasurement!.GpuStopped);
            Assert.False(c.LastGpuMeasurement.GpuFaster);
            Assert.True(c.LastGpuMeasurement.GpuNsPerPixel > c.LastGpuMeasurement.CpuNsPerPixel);
            Assert.Equal(cpu.ColorBuffer, c.ColorBuffer);
            Assert.Equal(cpu.ExitBuffer, c.ExitBuffer);
            Assert.Equal(cpu.LastSolidFilled, c.LastSolidFilled);

            c.Calculate(ct);
            Assert.Equal(2, k.Calls.Count);   // the CPU at once
            Assert.Equal("CPU faster", c.LastGpuRoute.Reason);
            Assert.Equal(cpu.ColorBuffer, c.ColorBuffer);
        });
    }

    [Fact]
    public void A_Forced_Gpu_And_An_Explicit_Live_Single_Are_Never_Stopped()
    {
        var ct = TestContext.Current.CancellationToken;
        int longer = (int)(3 * OdeGpuRoute.MinGiveUpMs);
        var k = new SlowKernel { FinishMs = longer };
        On(k, OdeGpuRoute.Mode.Gpu, () => { var c = Hh(gpu: true); c.Calculate(ct); Assert.StartsWith("Vulkan", c.LastGpuBackend); });
        k = new SlowKernel { FinishMs = longer };
        On(k, OdeGpuRoute.Mode.Auto, () =>
        {
            var c = Hh(gpu: true);
            c.LiveFrame = true;
            c.LivePrecision = LivePrecision.Single;
            c.Calculate(ct);
            Assert.StartsWith("Vulkan", c.LastGpuBackend);
            Assert.False(c.LastGpuMeasurement!.GpuStopped);
        });
    }

    [Fact]
    public void A_Cancelled_First_Frame_Records_Nothing()
    {
        var k = new SlowKernel();
        On(k, OdeGpuRoute.Mode.Auto, () =>
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var c = Hh(gpu: true);
            c.Calculate(cts.Token);
            Assert.Null(c.LastGpuMeasurement);
            Assert.Null(OdeGpuRoute.Known(OdeTraceBackends.Vulkan!, HenonHeilesGpu.Family.Key, false, 64 * 48));
        });
    }

    // ── Chunk sizes ───────────────────────────────────────────────────────

    /// <summary>A frame of <paramref name="items"/> on a model GPU: a pass costs budget x (items running,
    /// but at least <paramref name="resident"/>: a GPU that is not full is no faster) x <paramref name="msPerItemAttempt"/>.
    /// Returns the longest pass and the chunk sizes.</summary>
    private static (double Longest, List<int> Chunks) Frame(OdePassBudget b, int items, double msPerItemAttempt, int resident,
        Func<long, int, long> drain)
    {
        double longest = 0;
        var chunks = new List<int>();
        for (int first = 0, n; first < items; first += n)
        {
            n = b.Items("f", true, Math.Min(Chunk, items - first));
            chunks.Add(n);
            int budget = b.Start("f", true, n);
            long running = n;
            for (int pass = 0; ; pass++)
            {
                double ms = budget * msPerItemAttempt * Math.Max(resident, running);
                longest = Math.Max(longest, ms);
                long after = drain(running, pass);
                if (after == 0) { b.Finished("f", true, budget, ms, running, n); break; }
                budget = b.Next("f", true, budget, ms, running, n);
                running = after;
            }
        }
        return (longest, chunks);
    }

    private static long Drain(long running, int pass) => pass switch { 0 => running * 9 / 10, 1 => running * 8 / 10, 2 => running / 2, < 9 => running / 3, _ => 0 };

    [Fact]
    public void No_Pass_Nears_The_Gpu_Timeout_At_The_Measured_Cost()
    {
        const double cost = 2340.0 / (16 * 35_250);   // ms per item and attempt, GT 710, Black Hole + Ring fp64
        Assert.True(16 * cost * Chunk > 8 * TdrMs);     // what a full chunk at the floor would take
        var b = new OdePassBudget(Target);
        for (int frame = 0; frame < 3; frame++)
        {
            var (longest, chunks) = Frame(b, 100_000, cost, 64, Drain);
            Assert.True(longest < TdrMs / 4, $"frame {frame}: longest pass {longest:0} ms");
            if (frame > 0) Assert.True(longest <= Target * 1.05, $"frame {frame}: longest pass {longest:0} ms");
            Assert.All(chunks.SkipLast(1), n => Assert.True(n % 64 == 0 && n >= OdePassBudget.MinItems));
        }
    }

    [Fact]
    public void A_Fast_Gpu_Reaches_Full_Chunks_Within_Four()
    {
        // RTX 5080-like: 256 fp64 attempts on a full chunk took 393 ms (#2215), and it holds ~131,072 items.
        const double cost = 393.0 / 256 / Chunk;
        var b = new OdePassBudget(Target);
        var (longest, chunks) = Frame(b, 5 * Chunk, cost, 131_072, Drain);
        Assert.Equal(OdePassBudget.FirstItems, chunks[0]);
        Assert.True(chunks[1] > 4 * chunks[0] && chunks[2] > 4 * chunks[1], string.Join(' ', chunks));   // not full yet, so its time says less than proportional
        Assert.Equal(Chunk, chunks[3]);
        Assert.True(longest < TdrMs / 2, $"longest pass {longest:0} ms");
        Assert.Equal(Chunk, Frame(b, 2 * Chunk, cost, 131_072, Drain).Chunks[0]);   // kept for the next frame
    }

    [Fact]
    public void A_Chunk_That_Ends_In_One_Pass_Grows_Too_And_A_Tail_Teaches_Nothing()
    {
        var b = new OdePassBudget(Target);
        var chunks = Frame(b, 2 * Chunk, 1e-7, 131_072, (_, _) => 0).Chunks;   // a map that escapes at once
        Assert.Equal(new[] { 2048, 32_768, Chunk }, chunks.Take(3));

        b = new OdePassBudget(Target);
        b.Next("t", true, 16, 100, 4096, 4096);                      // busy, on target: 4,096 items at the floor
        Assert.Equal(4096, b.Items("t", true, Chunk));
        b.Next("t", true, 16, 0.1, 100, 4096);                       // tail passes
        b.Finished("t", true, 16, 0.1, 100, 4096);
        Assert.Equal(4096, b.Items("t", true, Chunk));
        Assert.Equal(1000, b.Items("t", true, 1000));                // never more than there are
        b.Next("t", true, 16, 100_000, 4096, 4096);                  // far too slow: down to a group
        Assert.Equal(OdePassBudget.MinItems, b.Items("t", true, Chunk));
    }
}
