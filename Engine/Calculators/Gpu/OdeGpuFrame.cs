// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// OdeGpuFrame.cs (#2049, physics epic #2048)
//
// One frame of an ODE family on the GPU template, shared by every family (Hénon-Heiles first,
// PR #2054, then three-body and the rest): the route (GPU compute allowed, the family's GPU /
// CPU / Auto selection), the precision, the kernel choice (OdeTraceBackends), Auto's
// measurement (OdeGpuRoute), and the split of the frame into pixels the GPU integrates and
// pixels the CPU labels at no cost (forbidden launches, launches already past the exit).
// The family supplies three delegates: the launch of a pixel (or "not a GPU item"), the store
// of a GPU outcome, and the CPU trace of a pixel (the trivial pixels, and Auto's timing).
//
// #2197 — in the live view the route follows GPU compute (the host's Ctrl+G, per calculator) instead
// of the per-region Lighting & FX "GPU render" opt-in (default off, so no live frame reached the GPU);
// outside it (posters, exports, batch) the opt-in still decides, and the batch's --gpu off keeps every
// frame on the CPU (OdeGpuRoute.Gate). Drag-preview frames may use the GPU. A live frame (set by
// the live host, ILiveFrameCalculator) whose family is in double may run in fp32 (LivePrecision
// Auto: when fp32 measures faster than the CPU; Single: always); the frame is then Approximate and
// the host renders one settle frame at the family's own precision. Consumer GPUs run fp64 at a small fraction of their fp32 rate, so Auto in double
// alone measured slower than a fast CPU and kept every frame there.
//
// #2214 — a trace that stops because the frame was cancelled (a drag, a zoom, the settle frame
// superseded) is not a GPU failure: the outcome says Cancelled and the family keeps its last route,
// so the status bar never shows "GPU error" for a frame the host threw away.
//
// #2049 part B — solid blocks (SolidBlockFill.cs) work here too: the rings of every tile are one GPU
// batch, uniform tiles are filled, and what is left is a second batch. Auto compares the two routes on
// the first batch, per traced pixel, so its measurement holds for full frames as well.
//
// #2348 — Auto's first frame on a GPU with slow doubles: the CPU is timed first, on a sample, and the
// GPU is stopped once it has run clearly longer than the CPU would need (OdeGpuRoute.GiveUpFactor). It
// used to run the whole frame first (492 s against 12 s for Black Hole + Ring on a GT 710).

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using FracturingFog.Render;

namespace FracturingFog.Calculators.Gpu;

public static class OdeGpuFrame
{
    /// <summary>The launch state of pixel <c>idx</c> into <c>state</c>; false = the CPU labels it (no integration).</summary>
    public delegate bool LaunchFn(int idx, Span<double> state);
    /// <summary>Store the GPU outcome of item <c>item</c> (pixel <c>idx</c>) from <c>r</c>.</summary>
    public delegate void StoreFn(int idx, OdeResult r, int item);
    /// <summary>Trace and store pixel <c>idx</c> on the CPU.</summary>
    public delegate void CpuPixelFn(int idx);

    /// <summary>How the frame ran. <see cref="Approximate"/>: a live frame in fp32 where the family's own
    /// precision is double (the host owes the view a settle frame).</summary>
    public sealed record Outcome(bool OnGpu, GpuRoute Route, string? Backend, OdeGpuRoute.Measurement? Measurement,
        bool Approximate = false, bool Cancelled = false);

    /// <summary>#2214 — the frame was cancelled before (or while) the GPU traced it: no route to report.</summary>
    public static readonly Outcome CancelledOutcome = new(false, default, null, null, Cancelled: true);

    /// <summary>Whether a frame runs in fp32: the family's own precision is single, or a live frame may
    /// trade double for fp32 (<paramref name="livePrecision"/> not Double).</summary>
    public static bool RunSingle(bool familySingle, bool live, LivePrecision livePrecision)
        => familySingle || (live && livePrecision != LivePrecision.Double);

    /// <summary>Run the frame on the GPU when the route allows. <paramref name="frame"/> is the calling
    /// calculator (its live flag, live precision and the host's GPU compute switch), <paramref name="fx"/>
    /// its Lighting &amp; FX (the GPU render switch outside the live host, OdeGpuRoute.Gate). #2234:
    /// <paramref name="cpuOnly"/> says why the frame needs the CPU trace (null: it does not).</summary>
    public static Outcome TryRun(FracturingFog.Rendering.ILiveFrameCalculator frame,
        in FracturingFog.Rendering.Lighting.LightingFxData fx, OdeGpuRoute.Mode mode, string envName, OdeJobTemplate t, int width, int height, byte[]? mask,
        LaunchFn launch, StoreFn store, CpuPixelFn cpuPixel, CancellationToken ct, SolidBlocks? solid = null, string? cpuOnly = null)
    {
        if (OdeGpuRoute.Gate(frame.GpuComputeAllowed, in fx) is { } gate)
            return new Outcome(false, gate, null, null);
        if (cpuOnly != null)
            return new Outcome(false, GpuRoute.Cpu("CPU measurement", cpuOnly), null, null);
        bool live = frame.LiveFrame;
        var livePrecision = frame.LivePrecision;
        if (mode == OdeGpuRoute.Mode.Cpu)
            return new Outcome(false, GpuRoute.Cpu("CPU forced", $"{envName} selects the CPU trace"), null, null);
        bool single = !t.DoubleOnly && RunSingle(t.Single, live, livePrecision);
        bool approximate = single && !t.Single;
        var kernel = OdeTraceBackends.KernelFor(OdeTraceBackends.Selection, needDouble: !single);
        if (kernel == null)
            return new Outcome(false, GpuRoute.Cpu("no GPU backend", "no D3D11 / Vulkan ODE kernel on this machine"), null, null);
        int pixels = width * height;
        var known = mode == OdeGpuRoute.Mode.Auto ? OdeGpuRoute.Known(kernel, t.Family.Key, single, pixels) : null;
        // Live Single is the user's explicit choice: fp32 on the GPU even where the CPU measured faster.
        bool forcedLiveSingle = approximate && livePrecision == LivePrecision.Single;
        if (known is { GpuFaster: false } && !forcedLiveSingle)
            return new Outcome(false, GpuRoute.Cpu("CPU faster", $"{known.Summary} ({(single ? "fp32" : "fp64")} on {kernel.DeviceName})"), null, known);

        int dim = t.Family.Dimension;
        double gpuMs = 0;   // the last batch's launches and trace
        // One batch: integrate the marked pixels (null = all) on the GPU, label the trivial ones on the
        // CPU, store both. Null = no result (cancelled, or the kernel failed).
        (List<int> Items, OdeResult R)? Batch(byte[]? marked, CancellationToken stop)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var items = new List<int>(marked == null ? pixels : 0);
            var trivial = new List<int>();
            Span<double> probe = stackalloc double[dim];
            for (int idx = 0; idx < pixels; idx++)
            {
                if (marked != null && marked[idx] == 0) continue;
                if (launch(idx, probe)) items.Add(idx); else trivial.Add(idx);
            }
            var r = t.Trace(kernel, items.Count, (first, n, dst) =>
            {
                Span<double> s = stackalloc double[dim];
                for (int i = 0; i < n; i++)
                {
                    launch(items[first + i], s);
                    for (int k = 0; k < dim; k++) dst[i * dim + k] = s[k];
                }
            }, single, stop);
            gpuMs = sw.Elapsed.TotalMilliseconds;
            if (r == null || ct.IsCancellationRequested) return null;
            Parallel.For(0, items.Count, i => store(items[i], r, i));
            Parallel.ForEach(trivial, idx => cpuPixel(idx));
            return (items, r);
        }
        Outcome Failed() => ct.IsCancellationRequested ? CancelledOutcome   // #2214: cancelled, not failed
            : new Outcome(false, Gpu3DRoute.AfterRender(false, kernel.LastError), null, null);

        var traced = solid != null ? solid.Rings(width, height) : mask;   // null = every pixel

        // Auto's first GPU frame here (#2348): the shader is built first, then the CPU traces every 8th row
        // of the pixels the first batch will trace (with solid blocks: the rings), then the GPU gets the
        // time the CPU would need for all of them, and half as much again. Past that it is the slower
        // route on this device: it stops at the end of its pass, and the frame goes to the CPU. Without
        // the limit a GPU with slow doubles ran the whole frame first, minutes for some families.
        bool measure = known == null && mode == OdeGpuRoute.Mode.Auto && mask == null;
        OdeGpuRoute.Measurement? m = known;
        double cpuNs = 0, limitMs = double.PositiveInfinity;
        long batchPixels = 0;
        if (measure)
        {
            kernel.Prepare(t.Family, single);
            if (t.Past != null) kernel.Prepare(t.Past.Family, single);   // #2263
            var sample = new List<int>();
            for (int i = 0; i < pixels; i++)
            {
                if (traced != null && traced[i] == 0) continue;
                batchPixels++;
                if (i / width % OdeGpuRoute.MeasureRowStride == 0) sample.Add(i);
            }
            var cpu = System.Diagnostics.Stopwatch.StartNew();
            try { Parallel.For(0, sample.Count, new ParallelOptions { CancellationToken = ct }, i => cpuPixel(sample[i])); }
            catch (OperationCanceledException) { return CancelledOutcome; }
            cpuNs = cpu.Elapsed.TotalMilliseconds * 1e6 / Math.Max(1, sample.Count);
            if (!forcedLiveSingle)
                limitMs = Math.Max(OdeGpuRoute.MinGiveUpMs, OdeGpuRoute.GiveUpFactor * cpuNs * batchPixels / 1e6);
        }
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (limitMs < int.MaxValue) limit.CancelAfter(TimeSpan.FromMilliseconds(limitMs));
        var first = Batch(traced, limit.Token);
        if (first == null && !ct.IsCancellationRequested && limit.IsCancellationRequested)
        {
            m = new OdeGpuRoute.Measurement(cpuNs, gpuMs * 1e6 / Math.Max(1, batchPixels), pixels, GpuStopped: true);
            OdeGpuRoute.Record(kernel, t.Family.Key, single, m);
            return new Outcome(false, GpuRoute.Cpu("CPU faster", $"{m.Summary} ({(single ? "fp32" : "fp64")} on {kernel.DeviceName})"), null, m);
        }
        if (first == null) return Failed();
        if (measure)
        {
            m = new OdeGpuRoute.Measurement(cpuNs, gpuMs * 1e6 / Math.Max(1, batchPixels), pixels);
            OdeGpuRoute.Record(kernel, t.Family.Key, single, m);
        }
        if (solid != null && Batch(solid.FillUniform(width, height), ct) == null) return Failed();
        string precision = single ? (approximate ? "fp32 live" : "fp32") : "fp64";
        string backend = $"{kernel.Backend} ({kernel.DeviceName}), {precision}";
        // #2196 — Reason is the device, so the status bar names it ("[GPU fp32 live: RTX 5080]").
        var route = GpuRoute.OnDevice(kernel.Backend, kernel.DeviceName, $"{precision}{(approximate ? " (the view settles to fp64)" : "")}")
            with { Mode = single ? precision : null };

        return new Outcome(true, route, backend, m, approximate);
    }
}

/// <summary>#2049 — the per-frame job settings of a family (everything but the items).
/// #2163: <paramref name="DoubleOnly"/> — the family has no fp32 form (Mixmaster: its velocities
/// fall past the float range), so a live frame never trades its double for fp32.</summary>
public sealed record OdeJobTemplate(OdeFamily Family, double[] FamilyParams, double RelTol, double AbsTol,
    double InitialStep, int MaxSteps, bool Single, bool DoubleOnly = false)
{
    /// <summary>#2263 — a second trace of the same launches, backward in time, for the Lagrangian descriptor of their
    /// past (null: none). Only that number is kept of it.</summary>
    public OdeJobTemplate? Past { get; init; }

    /// <summary>The job of <paramref name="count"/> launches.</summary>
    public OdeJob Of(int count, Action<int, int, double[]> launches, bool single) => new()
    {
        Family = Family, FamilyParams = FamilyParams, RelTol = RelTol, AbsTol = AbsTol, InitialStep = InitialStep, MaxSteps = MaxSteps,
        Count = count, Single = single, Launches = launches,
    };

    /// <summary>Trace on <paramref name="kernel"/>, the past too when there is one (null as <see cref="IOdeTraceKernel.Trace"/>).</summary>
    public OdeResult? Trace(IOdeTraceKernel kernel, int count, Action<int, int, double[]> launches, bool single, CancellationToken ct = default)
    {
        var r = kernel.Trace(Of(count, launches, single), ct);
        if (r == null || Past == null) return r;
        if (kernel.Trace(Past.Of(count, launches, single), ct) is not { } past) return null;
        r.LagrangianPast = past.Lagrangian;
        return r;
    }
}
