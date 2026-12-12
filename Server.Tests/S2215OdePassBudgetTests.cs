// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// #2215 — the ODE kernels' step budget (OdePassBudget). Measured on an RTX 5080 before the fix: the
// fp32 live frame steered one shared budget to ~9,000 attempts, the fp64 settle frame started there
// and its first pass took 10.5 s (D3D11 lost the device: "GPU error"); and tail passes grew the
// budget each next chunk started from (fp64 first passes of 1.6-1.7 s). After it, the worst pass of
// that frame was 393 ms.
//
// Independent checks (no GPU: the pass times are given, as the kernels measure them):
//   • the steering itself: toward the target, at most x4 up / x0.25 down per pass, within [Min, Max];
//   • a family / precision never measured starts at the floor;
//   • precisions and families are kept apart: fp32 steering never moves the fp64 start budget;
//   • tail passes (under half the chunk running) never teach the start budget, however short;
//   • a chunk with more items than the pass that taught the budget starts scaled down by that ratio
//     (a 1/8-scale drag preview then a full chunk), never up;
//   • the learned table is bounded (every User System text is its own family);
//   • replaying an fp32 live frame then a modelled fp64 settle frame (80x the cost per attempt), and
//     a 1/8-scale preview then a full frame, on a model where pass time grows with the items running
//     until the GPU is full: every pass stays under half the TDR limit.

using System;
using FracturingFog.Calculators.Gpu;
using Xunit;

namespace FracturingFog.Server.Tests;

public sealed class S2215OdePassBudgetTests
{
    private const double Target = 100, TdrMs = 2000;
    private const int Chunk = 1 << 18;

    [Fact]
    public void Steers_Toward_The_Target_Within_The_Clamps()
    {
        var b = new OdePassBudget(Target);
        Assert.Equal(512, b.Next("f", true, 256, 50, Chunk, Chunk));        // half the target: x2
        Assert.Equal(1024, b.Next("f", true, 256, 1, Chunk, Chunk));        // far under: x4 at most
        Assert.Equal(64, b.Next("f", true, 256, 10_000, Chunk, Chunk));     // far over: x0.25 at most
        Assert.Equal(OdePassBudget.Min, b.Next("f", true, 20, 10_000, Chunk, Chunk));
        Assert.Equal(OdePassBudget.Max, b.Next("f", true, OdePassBudget.Max, 1, Chunk, Chunk));
    }

    [Fact]
    public void A_Family_Never_Measured_Starts_At_The_Floor()
    {
        var b = new OdePassBudget(Target);
        Assert.Equal(OdePassBudget.Min, b.Start("f", true, Chunk));
        Assert.Equal(OdePassBudget.Min, b.Start("f", false, 64));
    }

    [Fact]
    public void Fp32_Steering_Never_Moves_The_Fp64_Or_Another_Familys_Start()
    {
        var b = new OdePassBudget(Target);
        int f32 = b.Start("spin", false, Chunk);
        for (int i = 0; i < 12; i++) f32 = b.Next("spin", false, f32, 10, Chunk, Chunk);
        Assert.True(b.Start("spin", false, Chunk) > 100_000, $"fp32 start {b.Start("spin", false, Chunk)}");
        Assert.Equal(OdePassBudget.Initial, b.Start("spin", true, Chunk));
        Assert.Equal(OdePassBudget.Initial, b.Start("henon", false, Chunk));
    }

    [Fact]
    public void Tail_Passes_Never_Teach_The_Start_Budget()
    {
        var b = new OdePassBudget(Target);
        int budget = b.Next("f", true, 256, 100, Chunk, Chunk);   // busy pass on target: learned 256
        Assert.Equal(256, b.Start("f", true, Chunk));
        for (int i = 0; i < 8; i++) budget = b.Next("f", true, budget, 5, Chunk / 2 - 1, Chunk);   // the tail: short passes
        Assert.True(budget > 256 * 1000, $"the tail's own budget grows ({budget})");
        Assert.Equal(256, b.Start("f", true, Chunk));
    }

    [Fact]
    public void A_Larger_Chunk_Starts_Scaled_Down_By_The_Items_Never_Up()
    {
        var b = new OdePassBudget(Target);
        const int preview = 14_560;   // 1280x728 at 1/8 scale
        b.Next("f", false, 4096, 100, preview, preview);         // learned 4096 with 14,560 running
        Assert.Equal(4096 * preview / Chunk, b.Start("f", false, Chunk));
        Assert.Equal(4096, b.Start("f", false, preview));
        Assert.Equal(4096, b.Start("f", false, 1000));            // fewer items: not raised
        b.Next("f", false, 64, 100, 20, 20);                      // a tiny job: the scaled start stays at the floor at worst
        Assert.Equal(OdePassBudget.Min, b.Start("f", false, Chunk));
    }

    [Fact]
    public void The_Learned_Table_Is_Bounded()
    {
        var b = new OdePassBudget(Target);
        for (int i = 0; i < OdePassBudget.MaxKeys; i++) b.Next($"user{i}", false, 512, 100, Chunk, Chunk);
        Assert.Equal(512, b.Start("user0", false, Chunk));
        b.Next("user-new", false, 512, 100, Chunk, Chunk);         // past the cap: the table starts over
        Assert.Equal(OdePassBudget.Initial, b.Start("user0", false, Chunk));
        Assert.Equal(512, b.Start("user-new", false, Chunk));
    }

    /// <summary>One chunk of <paramref name="n"/> items on a model GPU that holds <paramref name="resident"/>
    /// items at once: a pass costs budget x <paramref name="msPerAttempt"/> x the waves of running items
    /// (ceil(running / resident)). <paramref name="drain"/> gives the items still running after a pass
    /// from those before it. Returns the longest pass.</summary>
    private static double RunChunk(OdePassBudget b, string fam, bool dbl, int n, int resident, double msPerAttempt,
        Func<long, int, long> drain)
    {
        int budget = b.Start(fam, dbl, n);
        long running = n;
        double worst = 0;
        for (int pass = 0; running > 0 && pass < 200; pass++)
        {
            double ms = budget * msPerAttempt * Math.Ceiling((double)running / resident);
            worst = Math.Max(worst, ms);
            long after = drain(running, pass);
            if (after == 0) break;
            budget = b.Next(fam, dbl, budget, ms, running, n);
            running = after;
        }
        return worst;
    }

    // Two busy passes, then a tail of a few hundred slow items for six passes.
    private static long Drain(long running, int pass) => pass switch { 0 => running * 6 / 10, 1 => running / 2, < 8 => 300, _ => 0 };

    [Fact]
    public void An_Fp64_Settle_After_An_Fp32_Live_Frame_Stays_Under_Half_The_Tdr_Limit()
    {
        // fp32: ~100 ms at ~9,000 attempts with a full chunk (measured; ~2 waves on the RTX 5080 model);
        // fp64 ~80x the cost per attempt.
        const int resident = 131_072;
        const double f32Cost = 100.0 / 9000 / 2, f64Cost = f32Cost * 80;
        var b = new OdePassBudget(Target);
        for (int c = 0; c < 4; c++) RunChunk(b, "spin", false, Chunk, resident, f32Cost, Drain);   // the live frame
        double worst = 0;
        for (int c = 0; c < 4; c++) worst = Math.Max(worst, RunChunk(b, "spin", true, Chunk, resident, f64Cost, Drain));
        Assert.True(worst < TdrMs / 2, $"worst fp64 pass {worst:0} ms");
    }

    [Fact]
    public void A_Full_Frame_After_An_Eighth_Scale_Preview_Stays_Under_Half_The_Tdr_Limit()
    {
        // A GPU that holds few items at once (GT 710-like): pass time grows with every item.
        const int resident = 4096, preview = 14_560;
        const double cost = 0.05;
        var b = new OdePassBudget(Target);
        for (int i = 0; i < 6; i++) RunChunk(b, "spin", false, preview, resident, cost, Drain);   // drag previews
        double worst = 0;
        for (int c = 0; c < 4; c++) worst = Math.Max(worst, RunChunk(b, "spin", false, Chunk, resident, cost, Drain));
        Assert.True(worst < TdrMs / 2, $"worst full-frame pass {worst:0} ms");
    }
}
