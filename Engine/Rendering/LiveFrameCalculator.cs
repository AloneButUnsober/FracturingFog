// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// LiveFrameCalculator.cs (#2197, hardware-use epic #2195)
//
// A calculator that can render a live (interactive / playback) frame at a cheaper arithmetic than
// its final frames. The live render host marks the frames of an interactive job LiveFrame = true and
// passes its live-precision setting; a calculator that took the cheaper path reports
// LastFrameApproximate, and the host then queues one settle frame of the same view (the #1337
// temporal-settle follow-on, superseded by any new input) rendered with LiveFrame = false: the final
// arithmetic, exactly the frame a poster, export or batch render gives. Calculators made outside the
// live host (poster, batch, video, tests) never see LiveFrame = true, so they always render final,
// and keep the region's Lighting & FX "GPU render" switch as their GPU gate (unchanged by #2197).
//
// First users: the physics families on the GPU ODE template and the black hole tracer, whose final
// arithmetic is double while consumer GPUs run fp32 many times faster (#2197). The host also passes
// its GPU compute switch (Ctrl+G), which gates those GPU routes in the live view (they used to follow
// the per-region Lighting & FX "GPU render" opt-in, default off, so no live frame reached the GPU).

namespace FracturingFog.Rendering;

public interface ILiveFrameCalculator
{
    /// <summary>The next frame is a live frame (the host sets it per job; false = final).</summary>
    bool LiveFrame { get; set; }

    /// <summary>How live frames may trade arithmetic for speed (the host's setting).</summary>
    LivePrecision LivePrecision { get; set; }

    /// <summary>The last frame used a cheaper arithmetic than a final frame would (the host then
    /// owes the view one settle frame).</summary>
    bool LastFrameApproximate { get; }

    /// <summary>The live host's GPU compute switch (Ctrl+G), set per job. Null (default) outside the
    /// live host: posters, exports, batch and tests keep the pre-#2197 rule, the region's Lighting &amp;
    /// FX "GPU render" switch (and the batch's --gpu off, OdeGpuRoute.ComputeAllowed). Per calculator,
    /// not process-wide, so one host's switch never reaches another's calculators (or tests running
    /// in parallel).</summary>
    bool? GpuComputeAllowed { get; set; }
}
