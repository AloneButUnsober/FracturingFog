// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// UserSystemFateVolumeGpu.cs (#2253, Physics DSL P8 follow-up — epic #2159)
//
// The grid trace of a User System Volume on the GPU ODE route, the 2D User System route
// (UserSystemCalculator.TryGpu, #2162) with a 3D launch list. Every rule is the 2D one:
//   • the gate (GPU compute in the live view, GPU render elsewhere; --gpu off), OdeGpuRoute.Gate;
//   • fp32 only until #2163: GPU precision Single, or a live frame with live precision Auto /
//     Single (the frame is then approximate and the host renders a settle frame in double, on
//     the CPU);
//   • the system's GPU form (UserSystemGpu: no maps, attractor rules or sections yet);
//   • FF_GPU_USER_SYSTEM (UserSystemCalculator.GpuSelection) and Auto's measurement (OdeGpuFrame).
// The host computes each cell's launch (UserSystemScene.LaunchState(a, b, c)) and labels the
// outcome from the final state (UserSystemGpu.OutcomeOf), as for a pixel; cells whose launch ends
// at once (forbidden, an exit already true) are traced on the CPU at no cost.
//
// Cells are laid out as OdeGpuFrame's pixels: x = i (the first launch variable), "row" = (j, k)
// (width G, height G^2), so Auto's CPU timing on every 8th row is a sample of the whole volume.
// A volume whose third axis is the first param (two launch variables) has one scene per slice,
// each with its own param value (a family constant, FP(2)): one job per slice. The first slice
// decides the route; if it does not go to the GPU, the CPU traces the whole volume.

using System;
using System.Threading;

using FracturingFog.Calculators.Gpu;
using FracturingFog.Render;
using FracturingFog.Rendering;
using FracturingFog.Models;

namespace FracturingFog.Scattering;

public static class UserSystemFateVolumeGpu
{
    /// <summary>How a grid trace ran.</summary>
    public sealed record Result(bool OnGpu, GpuRoute Route, string? Backend, bool Approximate, bool Cancelled);

    private static readonly Result s_cancelled = new(false, default, null, false, true);

    /// <summary>Trace the volume's cells on the GPU when the route allows, filling the arrays; OnGpu false
    /// leaves them for the CPU (Route says why).</summary>
    public static Result TryTrace(ILiveFrameCalculator frame, FractalParameters p, UserSystemScene scene, UserSystemScene[]? slices,
        UserSystemLaunchBox box, int g, sbyte[] fates, float[] times, bool[] classified, CancellationToken ct)
    {
        var fx = p.Lighting;
        if (OdeGpuRoute.Gate(frame.GpuComputeAllowed, in fx) is { } gate) return new Result(false, gate, null, false, false);
        bool familySingle = p.UserSysGpuPrecision == BlackHoleGpuPrecision.Single;
        if (!OdeGpuFrame.RunSingle(familySingle, frame.LiveFrame, frame.LivePrecision))
            return new Result(false, GpuRoute.Cpu("fp64 not on GPU yet", UserSystemCalculator.Fp64Detail), null, false, false);
        var first = slices != null ? slices[0] : scene;
        if (UserSystemGpu.Job(first, out string? refusal) is not { } job0)
            return new Result(false, GpuRoute.Cpu("system not on GPU", refusal), null, false, false);
        var choice = OdeTraceBackends.Selection;
        if (UserSystemGpu.KnownFailure(job0.Family.Key, choice.ToString()) is { } failed)
            return new Result(false, GpuRoute.Cpu("GPU compile failed", failed), null, false, false);

        void Put(int cell, in UserSystemOutcome o)
        {
            fates[cell] = o.Valid ? (sbyte)o.Gate : UserSystemCalculator.ForbiddenGate;
            times[cell] = (float)o.Time;
            classified[cell] = o.Classified;
        }

        OdeGpuFrame.Outcome run;
        if (slices == null)
        {
            // One job: the whole volume, cell (i, j, k) at index (k G + j) G + i.
            (double A, double B, double C) At(int cell)
            {
                int i = cell % g, row = cell / g, j = row % g, k = row / g;
                return (UserSystemLaunchBox.At(box.CenterA, box.SpanA, i, g), UserSystemLaunchBox.At(box.CenterB, box.SpanB, j, g),
                        UserSystemLaunchBox.At(box.CenterC, box.SpanC, k, g));
            }
            run = OdeGpuFrame.TryRun(frame, fx, UserSystemCalculator.GpuSelection, "FF_GPU_USER_SYSTEM",
                job0 with { Single = familySingle }, g, g * g, null,
                (cell, st) => { var (a, b, c) = At(cell); return scene.NeedsIntegration(a, b, c, st); },
                (cell, r, item) => Put(cell, UserSystemGpu.OutcomeOf(scene, r, item)),
                cell =>
                {
                    Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
                    var (a, b, c) = At(cell);
                    Put(cell, scene.Trace3(a, b, c, s));
                },
                ct);
        }
        else
        {
            // One job per slice (param 0 = the slice's value); the first slice decides the route.
            run = default!;
            for (int k = 0; k < g; k++)
            {
                var sk = slices[k];
                var job = k == 0 ? job0 : UserSystemGpu.Job(sk, out _);
                if (job == null) return new Result(false, GpuRoute.Cpu("system not on GPU", refusal), null, false, false);
                int baseCell = k * g * g;
                (double A, double B) At(int idx)
                    => (UserSystemLaunchBox.At(box.CenterA, box.SpanA, idx % g, g), UserSystemLaunchBox.At(box.CenterB, box.SpanB, idx / g, g));
                var sliceRun = OdeGpuFrame.TryRun(frame, fx, UserSystemCalculator.GpuSelection, "FF_GPU_USER_SYSTEM",
                    job with { Single = familySingle }, g, g, null,
                    (idx, st) => { var (a, b) = At(idx); return sk.NeedsIntegration(a, b, st); },
                    (idx, r, item) => Put(baseCell + idx, UserSystemGpu.OutcomeOf(sk, r, item)),
                    idx =>
                    {
                        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
                        var (a, b) = At(idx);
                        Put(baseCell + idx, sk.Trace(a, b, s));
                    },
                    ct);
                if (sliceRun.Cancelled) return s_cancelled;
                if (!sliceRun.OnGpu)
                {
                    if (k == 0) { run = sliceRun; break; }
                    // A later slice fell back (a device error): trace it on the CPU, keep the GPU's slices.
                    System.Threading.Tasks.Parallel.For(0, g * g, new System.Threading.Tasks.ParallelOptions { CancellationToken = ct }, idx =>
                    {
                        Span<double> s = stackalloc double[ScatteringIntegrator.MaxDimension];
                        var (a, b) = At(idx);
                        Put(baseCell + idx, sk.Trace(a, b, s));
                    });
                    continue;
                }
                if (k == 0) run = sliceRun;
            }
        }
        if (run.Cancelled) return s_cancelled;
        if (!run.OnGpu)
        {
            if (run.Route.Detail is { } detail
                && (detail.Contains("compile failed", StringComparison.OrdinalIgnoreCase) || detail.Contains("dxc failed", StringComparison.Ordinal)))
                UserSystemGpu.RememberFailure(job0.Family.Key, choice.ToString(), detail);
            return new Result(false, run.Route, null, false, false);
        }
        return new Result(true, run.Route, run.Backend, run.Approximate, false);
    }
}
