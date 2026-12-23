// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// OdePassBudget.cs (#2215, physics epic #2048)
//
// The step budget of the resumable ODE kernels (OdeD3D11Kernel, OdeVulkanKernel): attempts per item
// per pass, steered toward a target time per pass so no dispatch trips the Windows GPU timeout
// (TDR, ~2 s). Two things broke that steering on fast GPUs (RTX 5080):
//   • one budget was shared by every family and precision. A live fp32 frame (#2197) steered it to
//     ~9,000 attempts at ~100 ms; the fp64 settle frame then started there, and fp64 runs at a small
//     fraction of the fp32 rate on consumer GPUs: its first pass took 10.5 s, D3D11 lost the device,
//     and the status bar said "GPU error" (measured at 1280x728, Spinning Binary - Levin Conservative);
//   • the budget kept growing through a chunk's tail, when only a few slow items are left and the
//     GPU is mostly idle (each pass is short however large the budget), and the next chunk then
//     started all its items on that grown budget (first passes of 1.6-1.7 s in fp64, at the limit).
// So the budget is kept per family and precision, and only passes where at least half of the chunk
// was still running (the GPU busy) teach the budget a chunk starts from; tail passes may grow their
// own budget, which ends with the chunk.
//
// Review of #2215 — two more starts that could run long:
//   • a budget is learned with the items that were running, and a chunk with more items starts from
//     it scaled down by that ratio. Drag previews go down to 1/8 scale (LowResPreview, 1/64 of the
//     pixels) and share the key of the full frame that follows; pass time grows at most about in
//     proportion to the items running (once the GPU is full it is proportional), so without the
//     scaling a budget steered to 100 ms on a preview could start a full chunk ~18x longer;
//   • a family / precision never measured starts at the floor (16 attempts), not 256: 256 fp64
//     attempts on a full chunk took 393 ms on the RTX 5080, and a GT 710 has roughly 1/60 of its
//     fp64 rate. The steering reaches the target from the floor in a few short passes (x4 each).
//
// #2348 — the floor is not always short: 16 attempts of Black Hole + Ring (fp64, elliptic integrals in
// software doubles) on 35,250 items took 2.3 s on a GT 710, so a full chunk of 2^18 would have run
// ~17 s in one dispatch. The items per chunk are therefore learned as well (Items): a family never
// measured starts with FirstItems, and each busy pass tells how many items the floor budget can run in
// the target time (pass time grows at most in proportion to the items), at most MaxItemsGrow times
// what it ran. A fast GPU reaches full chunks within its first four.

using System;
using System.Collections.Generic;

namespace FracturingFog.Calculators.Gpu;

public sealed class OdePassBudget
{
    public const int Min = 16;
    /// <summary>The budget of a family / precision never measured: the floor.</summary>
    public const int Initial = Min;
    /// <summary>Most attempts per item per pass.</summary>
    public const int Max = 1 << 20;
    /// <summary>Largest change of the budget from one pass to the next.</summary>
    public const double MaxGrow = 4.0, MaxShrink = 0.25;
    /// <summary>#2348 — items of the first chunk of a family / precision never measured, the fewest a chunk
    /// may be steered to, and the largest growth from what a pass ran.</summary>
    public const int FirstItems = 2048, MinItems = 64, MaxItemsGrow = 16;
    /// <summary>Learned keys kept (every User System text is its own family): past it the table starts over.</summary>
    public const int MaxKeys = 256;

    private readonly double _targetMs;
    private readonly Dictionary<(string Family, bool Double), (int Budget, long Running, int Items)> _learned = new();

    public OdePassBudget(double targetMs) => _targetMs = targetMs;

    /// <summary>#2348 — the items the next chunk may have, at most <paramref name="max"/>: whole groups of 64.</summary>
    public int Items(string family, bool dbl, int max)
    {
        int items = FirstItems;
        lock (_learned)
            if (_learned.TryGetValue((family, dbl), out var l)) items = l.Items;
        return items >= max ? max : Math.Max(MinItems, items / 64 * 64);
    }

    /// <summary>#2348 — the pass that finished the chunk: it says nothing about the step budget (its items
    /// may have needed fewer attempts), but a chunk that ran in <paramref name="ms"/> at this budget may
    /// grow in proportion.</summary>
    public void Finished(string family, bool dbl, int budget, double ms, long runningBefore, int count)
    {
        if (runningBefore * 2 < count) return;   // a tail pass
        int items = ItemsFor(runningBefore, ms, 1.0);
        lock (_learned)
        {
            if (_learned.TryGetValue((family, dbl), out var l)) { if (items > l.Items) _learned[(family, dbl)] = l with { Items = items }; }
            else Learn(family, dbl, budget, runningBefore, items);
        }
    }

    private int ItemsFor(long ran, double ms, double budgetOverFloor)
        => (int)Math.Clamp(ran * Math.Min(MaxItemsGrow, budgetOverFloor * _targetMs / Math.Max(ms, 0.01)), MinItems, int.MaxValue / 2);

    private void Learn(string family, bool dbl, int budget, long running, int items)
    {
        if (_learned.Count >= MaxKeys && !_learned.ContainsKey((family, dbl))) _learned.Clear();
        _learned[(family, dbl)] = (budget, Math.Max(1, running), items);
    }

    /// <summary>The budget the first pass of a chunk of <paramref name="count"/> items runs with: the
    /// learned one, scaled down when the chunk has more items than the pass that taught it.</summary>
    public int Start(string family, bool dbl, int count)
    {
        (int Budget, long Running, int Items) l;
        lock (_learned)
            if (!_learned.TryGetValue((family, dbl), out l)) return Initial;
        if (count <= l.Running) return l.Budget;
        return (int)Math.Max(Min, (double)l.Budget * l.Running / Math.Max(1, count));
    }

    /// <summary>The budget of the next pass, after a pass of <paramref name="budget"/> attempts took
    /// <paramref name="ms"/> with <paramref name="runningBefore"/> of the chunk's <paramref name="count"/>
    /// items running at its start. A pass with at least half the chunk running also sets the budget
    /// the next chunk starts from (with the items it ran). A cancelled pass must not be passed here:
    /// its time is cut short.</summary>
    public int Next(string family, bool dbl, int budget, double ms, long runningBefore, int count)
    {
        double scale = ms > 0.01 ? Math.Clamp(_targetMs / ms, MaxShrink, MaxGrow) : MaxGrow;
        int next = (int)Math.Clamp(budget * scale, Min, Max);
        if (runningBefore * 2 >= count)
            lock (_learned) Learn(family, dbl, next, runningBefore, ItemsFor(runningBefore, ms, (double)budget / Min));
        return next;
    }
}
