// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

using FracturingFog.Abstractions.Animation;
using FracturingFog.Models;

namespace FracturingFog.Render
{
    /// <summary>
    /// #2198 (U2 of #2195) — a render host that can play a region's animation from a
    /// look-ahead frame cache: upcoming frames are rendered in the background and shown
    /// from the cache, so a heavy animation plays at the display rate once its loop is
    /// cached. Implemented by the Engine's <c>FractalRenderHost</c>; the shell's animation
    /// bus host reaches it through this contract (UI.Avalonia does not reference Engine).
    /// </summary>
    public interface IAnimationLookAhead
    {
        /// <summary>Start playing <paramref name="data"/> from the cache over the host's
        /// current view and parameters (its pose at time 0 = those parameters, as the batch
        /// video's first frame). Returns false with <paramref name="reason"/> when the view
        /// cannot be cached; the caller then plays the animation live.</summary>
        bool StartAnimationLookAhead(AnimationData data, AnimationSettings settings, out string? reason);

        /// <summary>Stop playback and drop the cache. No-op when not playing.</summary>
        void StopAnimationLookAhead();

        /// <summary>#1245 — hold playback at the frame shown (the cache keeps filling), or go on.</summary>
        void SetAnimationLookAheadPaused(bool paused) { }

        /// <summary>True while an animation plays from the cache.</summary>
        bool IsAnimationLookAheadActive { get; }
    }
}
