// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// Abstractions/Render/FrameLandedEventArgs.cs
//
// #2328 — what IFractalRenderHost.FrameLanded passes: whether the landed frame answers the
// latest Trigger. The interactive pacer (#1757) counts only those. A progressive chain's
// follow-on stage, or a 3D frame kept running across a newer Trigger, also lands; counted as
// the paced render's landing, it fired the next move while the paced frame was still
// calculating, and a 3D drag then kept two paced jobs in flight (about twice the latency).

using System;

namespace FracturingFog.Render
{
    /// <summary>#2328 — the event data of <see cref="IFractalRenderHost.FrameLanded"/>.</summary>
    public sealed class FrameLandedEventArgs : EventArgs
    {
        /// <summary>A landed frame of the latest Trigger (shared, no allocation per frame).</summary>
        public static readonly FrameLandedEventArgs Latest = new(true);

        /// <summary>A landed frame of an older Trigger (shared).</summary>
        public static readonly FrameLandedEventArgs Older = new(false);

        private FrameLandedEventArgs(bool answersLatestTrigger) => AnswersLatestTrigger = answersLatestTrigger;

        /// <summary>The frame belongs to the latest Trigger: a render started since then has not
        /// reached the screen yet. False for a follow-on stage or a kept 3D frame of an older
        /// Trigger that lands after a newer one started.</summary>
        public bool AnswersLatestTrigger { get; }

        /// <summary>True unless <paramref name="e"/> is an older Trigger's landing. A host that
        /// passes plain <see cref="EventArgs"/> counts every landing, as before #2328.</summary>
        public static bool CountsForPacer(EventArgs? e) => e is not FrameLandedEventArgs f || f.AnswersLatestTrigger;
    }
}
