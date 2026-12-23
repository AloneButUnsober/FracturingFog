// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// OdeGpuRoute.cs (#2049, physics epic #2048)
//
// Where an ODE family's frame runs when the GPU is allowed (Gate, #2197), shared by every family on the GPU ODE
// template. The GPU and CPU traces are the same arithmetic, so the path is a speed choice and
// the answer depends on the hardware (the Buddhabrot #1220 / mirror spheres #1443 / black hole
// #1926 pattern): Auto measures on the first GPU frame (per kernel, family and precision; the GPU stops
// there when it takes clearly longer than the CPU would, #2348), keeps
// the faster path, and re-measures when the pixel count moves by more than RemeasureFactor.
// A family's env variable (e.g. FF_GPU_HENON_HEILES) forces either path.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace FracturingFog.Calculators.Gpu;

public static class OdeGpuRoute
{
    public enum Mode { Auto, Gpu, Cpu }

    /// <summary>Re-measure when the pixel count differs from the measured frame by more than this factor.</summary>
    public const double RemeasureFactor = 4.0;
    /// <summary>Auto times the CPU on every this-many-th row of the first GPU frame.</summary>
    public const int MeasureRowStride = 8;
    /// <summary>#2348 — Auto's first GPU frame may take this many times what the CPU would need (and at
    /// least MinGiveUpMs); past it the GPU stops and the frame, and those after it, trace on the CPU.</summary>
    public const double GiveUpFactor = 1.5;
    /// <summary>#2348 — the least time Auto's first GPU frame gets, so that a short frame is not judged by
    /// the start-up of the device.</summary>
    public const double MinGiveUpMs = 250;

    /// <summary>The shared GPU / CPU / Auto switch of the ODE families (FF_GPU_ODE); a family's own
    /// variable, where it has one, overrides it. A set value overrides for the calling thread only (tests).</summary>
    public static Mode Shared
    {
        get => t_shared ?? s_shared;
        set => t_shared = value;
    }
    private static readonly Mode s_shared = Parse(Environment.GetEnvironmentVariable("FF_GPU_ODE"));
    [ThreadStatic] private static Mode? t_shared;

    /// <summary>#2197 — whether the physics GPU routes (this template and the black hole tracer) may
    /// use the GPU in this process: the batch's --gpu (off = false). The live view's Ctrl+G reaches
    /// them per calculator instead (ILiveFrameCalculator.GpuComputeAllowed, see <see cref="Gate"/>),
    /// so a host's switch never changes another host's frames. Default true.</summary>
    public static bool ComputeAllowed
    {
        get => Volatile.Read(ref s_computeAllowed);
        set => Volatile.Write(ref s_computeAllowed, value);
    }
    private static bool s_computeAllowed = true;

    /// <summary>#2197 — the gate of the physics GPU routes: null when the frame may try the GPU, else
    /// the route that says why not. In the live host (<paramref name="hostAllowed"/> set) its GPU
    /// compute switch (Ctrl+G) decides; outside it (null: posters, exports, batch, tests) the region's
    /// Lighting &amp; FX "GPU render" switch decides, as before #2197 (off = nothing requested). Either
    /// way the process switch (batch --gpu off) keeps the frame on the CPU.</summary>
    public static FracturingFog.Render.GpuRoute? Gate(bool? hostAllowed, in FracturingFog.Rendering.Lighting.LightingFxData fx)
        => Gate(hostAllowed, in fx, ComputeAllowed);

    /// <summary><see cref="Gate(bool?, in FracturingFog.Rendering.Lighting.LightingFxData)"/> with the process switch
    /// given (tests: the real one is process-wide).</summary>
    public static FracturingFog.Render.GpuRoute? Gate(bool? hostAllowed, in FracturingFog.Rendering.Lighting.LightingFxData fx, bool processAllowed)
    {
        if (hostAllowed == false)
            return FracturingFog.Render.GpuRoute.Cpu("GPU compute off", "GPU compute is off (Ctrl+G toggles it)");
        if (hostAllowed == null && !fx.UseGpuRender)
            return FracturingFog.Render.GpuRoute.NotRequested;
        if (!processAllowed)
            return FracturingFog.Render.GpuRoute.Cpu("GPU compute off", "GPU compute is off (--gpu off)");
        return null;
    }

    public static Mode Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "1" or "true" or "on" or "yes" or "gpu" => Mode.Gpu,
        "0" or "false" or "off" or "no" or "cpu" => Mode.Cpu,
        _ => Mode.Auto,
    };

    /// <summary>One measured comparison: trace cost per pixel on each path. <paramref name="GpuStopped"/>
    /// (#2348): the GPU was stopped at its time limit, so its cost is at least this.</summary>
    public sealed record Measurement(double CpuNsPerPixel, double GpuNsPerPixel, int Pixels, bool GpuStopped = false)
    {
        public bool GpuFaster => GpuNsPerPixel < CpuNsPerPixel;
        public bool Covers(int pixels) => pixels <= Pixels * RemeasureFactor && Pixels <= pixels * RemeasureFactor;
        public string Summary => $"measured CPU {CpuNsPerPixel:0.#} vs GPU {(GpuStopped ? "over " : "")}{GpuNsPerPixel:0.#} ns/pixel";
    }

    /// <summary>#2197 — measurements kept per kernel / family / precision, one per frame size: since
    /// preview frames use the GPU too, a drag preview (a quarter or less of the pixels) and the full
    /// frame each keep their own instead of re-measuring over each other.</summary>
    public const int MaxSizesKept = 4;

    private static readonly ConditionalWeakTable<object, Dictionary<(string, bool), List<Measurement>>> s_decisions = new();

    /// <summary>The kept measurement for this kernel / family / precision covering <paramref name="pixels"/>
    /// (the closest in size), or null.</summary>
    public static Measurement? Known(object kernel, string family, bool single, int pixels)
    {
        if (!s_decisions.TryGetValue(kernel, out var d)) return null;
        lock (d)
        {
            if (!d.TryGetValue((family, single), out var list)) return null;
            Measurement? best = null;
            foreach (var m in list)
                if (m.Covers(pixels) && (best == null || Math.Abs(Math.Log((double)m.Pixels / pixels)) < Math.Abs(Math.Log((double)best.Pixels / pixels))))
                    best = m;
            return best;
        }
    }

    /// <summary>Keep <paramref name="m"/>, replacing a kept measurement of the same size (within
    /// RemeasureFactor) or, past <see cref="MaxSizesKept"/> sizes, the oldest.</summary>
    public static void Record(object kernel, string family, bool single, Measurement m)
    {
        var d = s_decisions.GetOrCreateValue(kernel);
        lock (d)
        {
            if (!d.TryGetValue((family, single), out var list)) d[(family, single)] = list = new List<Measurement>();
            int same = list.FindIndex(k => k.Covers(m.Pixels) && Math.Abs(Math.Log((double)k.Pixels / m.Pixels)) < Math.Log(2.0));
            if (same >= 0) list.RemoveAt(same);
            else if (list.Count >= MaxSizesKept) list.RemoveAt(0);
            list.Add(m);
        }
    }
}
