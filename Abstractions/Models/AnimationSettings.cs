// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// AnimationSettings.cs
//
// App-global animation preferences (Animation Roadmap Phase 6). Lives in the
// shared FracturingFog.Abstractions assembly, namespace FracturingFog.Models,
// alongside SlideshowSettings so both shells can bind to it. Persisted via
// AnimationSettingsStore.

namespace FracturingFog.Models
{
    /// <summary>User-tunable, app-global animation settings. Distinct from a
    /// per-animation asset — these bound playback across every animation.</summary>
    public sealed class AnimationSettings
    {
        /// <summary>Manual override for the animated-param ceiling. <c>0</c>
        /// (default) = derive automatically from hardware + whether the leg
        /// animates a 3D-raymarched param
        /// (<c>AnimatedParamCeilingPolicy.DefaultCeiling</c>). A positive
        /// value pins the ceiling regardless of hardware; the bus drops the
        /// most expensive tracks beyond it.</summary>
        public int AnimatedParamCeilingOverride { get; set; }

        /// <summary>#2198 — play a region's animation from a look-ahead frame cache: the
        /// next frames render in the background and playback shows cached frames, so a
        /// heavy animation plays at <see cref="LookAheadFps"/> once its loop is cached.
        /// Off by default (the animation plays live, frame by frame).</summary>
        public bool LookAheadEnabled { get; set; }

        /// <summary>#2198 — what playback does when the next frame is not cached yet:
        /// wait for it (smooth, slower than real time) or skip ahead (real time).</summary>
        public AnimationLookAheadMode LookAheadMode { get; set; } = AnimationLookAheadMode.Wait;

        /// <summary>#2198 — most memory the frame cache may hold, in MB; 0 (the default) =
        /// automatic, a quarter of this computer's memory (<see cref="ResolveLookAheadBudgetMb"/>).
        /// When a loop does not fit at the window's size, its frames are cached smaller.</summary>
        public int LookAheadBudgetMb { get; set; }

        /// <summary>#2198 — frames a second of cached playback (the batch video's
        /// <c>--fps</c>: frame k is the pose at k / fps).</summary>
        public int LookAheadFps { get; set; } = DefaultLookAheadFps;

        /// <summary>#2198 — how cached frames render: as the live view plays them (fast:
        /// physics families in fp32 on the GPU, no temporal AA), or as a batch video renders
        /// them (the same pixels as <c>--batch --animation</c>, often far slower).</summary>
        public AnimationLookAheadQuality LookAheadQuality { get; set; } = AnimationLookAheadQuality.Live;

        /// <summary>The automatic budget when the computer's memory is unknown.</summary>
        public const int DefaultLookAheadBudgetMb = 1024;
        public const int MinLookAheadBudgetMb = 64;
        /// <summary>Bounds of the automatic budget (a quarter of the memory).</summary>
        public const int MinAutoLookAheadBudgetMb = 512;
        public const int MaxAutoLookAheadBudgetMb = 16384;

        /// <summary>The budget in MB for <paramref name="settingMb"/>: a positive setting,
        /// clamped to the bounds; 0 or less = a quarter of <paramref name="totalMemoryBytes"/>
        /// (512 MB to 16 GB; <see cref="DefaultLookAheadBudgetMb"/> when it is unknown).</summary>
        public static int ResolveLookAheadBudgetMb(int settingMb, long totalMemoryBytes)
        {
            if (settingMb > 0) return System.Math.Clamp(settingMb, MinLookAheadBudgetMb, MaxLookAheadBudgetMb);
            if (totalMemoryBytes <= 0) return DefaultLookAheadBudgetMb;
            long quarter = totalMemoryBytes / 4 / (1024 * 1024);
            return (int)System.Math.Clamp(quarter, MinAutoLookAheadBudgetMb, MaxAutoLookAheadBudgetMb);
        }
        public const int MaxLookAheadBudgetMb = 65536;
        public const int DefaultLookAheadFps = 30;
        public const int MinLookAheadFps = 1;
        public const int MaxLookAheadFps = 120;
    }

    /// <summary>#2198 — how look-ahead frames render.</summary>
    public enum AnimationLookAheadQuality
    {
        /// <summary>As the live view plays the animation (live precision, GPU compute switch,
        /// spatial AA, no temporal AA).</summary>
        Live,
        /// <summary>As a batch video renders the frame (same pixels as <c>--batch --animation</c>).</summary>
        Final,
    }

    /// <summary>#2198 — cached playback when the next frame is not ready.</summary>
    public enum AnimationLookAheadMode
    {
        /// <summary>Hold the current frame until the next one is cached (smooth).</summary>
        Wait,
        /// <summary>Keep real time and skip frames that are not cached yet.</summary>
        Drop,
    }
}
