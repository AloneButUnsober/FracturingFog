// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// What a finished frame says about itself for the status bar's badges (#2272): the arithmetic it used, its
// own readout, and how far to trust it. The calculators state these through interfaces; a list of types here
// used to pick them, and left out the ones nobody added.

using System;

using FracturingFog.Calculators;
using FracturingFog.Interefaces;
using FracturingFog.Models;
using FracturingFog.Render;

namespace FracturingFog.Rendering
{
    public sealed partial class FractalRenderHost
    {
        /// <summary>#2272 — <paramref name="info"/> with what <paramref name="calc"/> says about the frame it just drew.</summary>
        public static RenderFrameInfo Describe(RenderFrameInfo info, object calc, FractalParameters p, bool approximate)
        {
            var readout = calc as IFrameReadoutSource;
            return info with
            {
                PrecisionLabel = (calc as IPrecisionLabelSource)?.LastPrecisionLabel,
                Readout = readout?.LastReadout,
                ReadoutIsProblem = readout?.LastReadout != null && readout.LastReadoutIsProblem,
                Trust = TrustOf(calc, info.FractalType, p),
                Approximate = approximate,
            };
        }

        /// <summary>#2272 — the trust numbers of the frame <paramref name="calc"/> last drew, or null for a type that
        /// has none. Escape counts still on the GPU are not fetched for this.</summary>
        public static FrameTrust? TrustOf(object calc, FractalType type, FractalParameters p)
        {
            try
            {
                if (calc is ITrustSource t) return t.Trust?.Count();
                if (calc is MandelbrotCalculator m)
                {
                    if (m.GpuFrameCounts == null && m.IterationsOnGpu) return null;
                    var c = IterationRescue.Count(m);
                    return c.Pixels > 0 ? new FrameTrust(c.Pixels, AtIterationCap: c.InSet, LateEscapes: c.Late) : null;
                }
                if (calc is EscapeTimeCalculator e) return e.IterationsOnGpu ? null : CapHits(e.IterationBuffer, e.Width * e.Height, e.MaxIterations);
                if (calc is IIterationCountSource g) return CapHits(g.IterationCounts, g.Pixels, g.IterationCap);
                if (BasinFieldPass.OutcomesOf(calc, type, p) is not { } o) return null;
                long launches = 0, undecided = 0;
                foreach (int k in o.Outcomes)
                {
                    if (k < -1) continue;
                    launches++;
                    if (k < 0) undecided++;
                }
                // A frame that could not be drawn has nothing to count.
                return launches == 0 || (undecided == launches && calc is IFrameReadoutSource { LastReadoutIsProblem: true })
                    ? null : new FrameTrust(launches, Undecided: undecided);
            }
            catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or InvalidOperationException)
            {
                return null;   // The buffers were resized under the count: the next frame has its own.
            }
        }

        private static FrameTrust? CapHits(int[]? iterations, int pixels, int cap)
        {
            if (iterations == null || pixels <= 0 || iterations.Length < pixels) return null;
            int at = 0, late = 0, lateFrom = IterationRescue.LateFrom(cap);
            for (int i = 0; i < pixels; i++)
            {
                if (iterations[i] >= cap) at++;
                else if (iterations[i] >= lateFrom) late++;
            }
            return new FrameTrust(pixels, AtIterationCap: at, LateEscapes: late);
        }
    }
}
