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
    /// its Lighting &amp; FX (the GPU render switch outside the live host, OdeGpuRoute.Gate).</summary>
    public static Outcome TryRun(FracturingFog.Rendering.ILiveFrameCalculator frame,
        in FracturingFog.Rendering.Lighting.LightingFxData fx, OdeGpuRoute.Mode mode, string envName, OdeJobTemplate t, int width, int height, byte[]? mask,
        LaunchFn launch, StoreFn store, CpuPixelFn cpuPixel, CancellationToken ct)
    {
        if (OdeGpuRoute.Gate(frame.GpuComputeAllowed, in fx) is { } gate)
            return new Outcome(false, gate, null, null);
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

        var sw = System.Diagnostics.Stopwatch.StartNew();
        int dim = t.Family.Dimension;
        var items = new List<int>(pixels);
        var trivial = new List<int>();
        Span<double> probe = stackalloc double[dim];
        for (int idx = 0; idx < pixels; idx++)
        {
            if (mask != null && mask[idx] == 0) continue;
            if (launch(idx, probe)) items.Add(idx); else trivial.Add(idx);
        }
        var job = new OdeJob
        {
            Family = t.Family, FamilyParams = t.FamilyParams, RelTol = t.RelTol, AbsTol = t.AbsTol,
            InitialStep = t.InitialStep, MaxSteps = t.MaxSteps, Count = items.Count, Single = single,
            Launches = (first, n, dst) =>
            {
                Span<double> s = stackalloc double[dim];
                for (int i = 0; i < n; i++)
                {
                    launch(items[first + i], s);
                    for (int k = 0; k < dim; k++) dst[i * dim + k] = s[k];
                }
            },
        };
        var r = kernel.Trace(job, ct);
        double gpuMs = sw.Elapsed.TotalMilliseconds;
        if (r == null)
            return ct.IsCancellationRequested ? CancelledOutcome   // #2214: cancelled, not failed
                : new Outcome(false, Gpu3DRoute.AfterRender(false, kernel.LastError), null, null);
        if (ct.IsCancellationRequested) return CancelledOutcome;
        Parallel.For(0, items.Count, i => store(items[i], r, i));
        Parallel.ForEach(trivial, idx => cpuPixel(idx));
        string precision = single ? (approximate ? "fp32 live" : "fp32") : "fp64";
        string backend = $"{kernel.Backend} ({kernel.DeviceName}), {precision}";
        // #2196 — Reason is the device, so the status bar names it ("[GPU fp32 live: RTX 5080]").
        var route = GpuRoute.OnDevice(kernel.Backend, kernel.DeviceName, $"{precision}{(approximate ? " (the view settles to fp64)" : "")}")
            with { Mode = single ? precision : null };

        OdeGpuRoute.Measurement? m = known;
        if (known == null && mode == OdeGpuRoute.Mode.Auto && mask == null && !ct.IsCancellationRequested)
        {
            // Auto's first GPU frame here: time the CPU on every 8th row of the same frame
            // (writing the same values the GPU wrote, so the frame is unchanged).
            int rows = 0, stride = OdeGpuRoute.MeasureRowStride;
            var cpu = System.Diagnostics.Stopwatch.StartNew();
            Parallel.For(0, (height + stride - 1) / stride, new ParallelOptions { CancellationToken = ct }, rr =>
            {
                int y = rr * stride;
                for (int x = 0; x < width; x++) cpuPixel(y * width + x);
                Interlocked.Increment(ref rows);
            });
            // The rows the CPU just traced are re-stored from the GPU so the frame stays one path's output.
            Parallel.For(0, items.Count, i => { if (items[i] / width % stride == 0) store(items[i], r, i); });
            m = new OdeGpuRoute.Measurement(cpu.Elapsed.TotalMilliseconds * 1e6 / Math.Max(1, rows * width),
                gpuMs * 1e6 / Math.Max(1, pixels), pixels);
            OdeGpuRoute.Record(kernel, t.Family.Key, single, m);
        }
        return new Outcome(true, route, backend, m, approximate);
    }
}

/// <summary>#2049 — the per-frame job settings of a family (everything but the items).
/// #2163: <paramref name="DoubleOnly"/> — the family has no fp32 form (Mixmaster: its velocities
/// fall past the float range), so a live frame never trades its double for fp32.</summary>
public sealed record OdeJobTemplate(OdeFamily Family, double[] FamilyParams, double RelTol, double AbsTol,
    double InitialStep, int MaxSteps, bool Single, bool DoubleOnly = false);
