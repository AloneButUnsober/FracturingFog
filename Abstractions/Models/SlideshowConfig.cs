// SPDX-License-Identifier: AGPL-3.0-or-later
// SPDX-FileCopyrightText: 2026 Bradley Brown

// SlideshowConfig.cs
//
// Superset configuration for the unified Slideshow / Video-Slideshow dialog.
// Wraps the legacy timing DTO (SlideshowSettings) and adds the new
// per-config knobs: type (Image vs Video), region/theme/fractal-type/quality
// filter lists, adaptive-sweep block, post-FX block, audio toggle, and an
// embedded VideoSettings sub-DTO that is populated only when Type=Video.
//
// One config is the "active" config; the library persists a keyed collection
// so the user can author, name, save, delete, import, and export slideshow
// presets. The legacy single-file settings (%APPDATA%\FracturingFog\
// slideshow-settings.json) is migrated into a "Default" entry on first load.

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FracturingFog.Models
{
    /// <summary>Whether the active config drives an image slideshow
    /// (cross-fade between regions/themes) or a video slideshow
    /// (animated zoom legs).</summary>
    public enum SlideshowType
    {
        /// <summary>Classic slideshow — region + theme cross-fade.</summary>
        Image = 0,
        /// <summary>Video Zoom slideshow — animated zoom per leg.</summary>
        Video = 1,
        /// <summary>Animation slideshow — each leg picks a region + theme +
        /// animation triple and plays the animation live during the leg's
        /// hold. Falls back to a static leg when no library animation is
        /// compatible with the chosen region (Animation Roadmap Phase 4).</summary>
        Animation = 2,
    }

    /// <summary>#2082 — where a slideshow's regions come from. The names
    /// themselves are stored in <see cref="SlideshowConfig.IncludedRegions"/>;
    /// this says how to read that list, so an empty hand-pick is never
    /// mistaken for "everything" (see <c>SlideshowPlaylist.RegionRestriction</c>).</summary>
    public enum SlideshowRegionPick
    {
        /// <summary>Every region the fractal-type and quality filters allow. A
        /// non-empty <c>IncludedRegions</c> (presets saved before #2082) still
        /// restricts to that list.</summary>
        AllMatching = 0,
        /// <summary>Only the regions in <c>IncludedRegions</c>; none picked = none play.</summary>
        HandPicked = 1,
        /// <summary>The regions starred in the Library when the preset was saved,
        /// stored in <c>IncludedRegions</c> (so --batch plays the same set); none = none play.</summary>
        Favourites = 2,
    }

    /// <summary>#2082 — which colour themes a slideshow uses.</summary>
    public enum SlideshowThemePick
    {
        /// <summary>Any library theme that suits the region's zoom (or, for presets
        /// saved before #2082, the <c>IncludedColorThemes</c> list / the random
        /// generator, as before).</summary>
        Any = 0,
        /// <summary>Each region's own curated themes (Region editor), falling back
        /// to any theme for a region that has none.</summary>
        RegionOwn = 1,
        /// <summary>A freshly generated random theme every time
        /// (<c>SlideshowSettings.RandomizeThemes</c>).</summary>
        Random = 2,
        /// <summary>Only the themes in <c>IncludedColorThemes</c>.</summary>
        Picked = 3,
    }

    /// <summary>Per-frame iteration-cap policy applied during video record /
    /// slideshow playback. Trades image quality for sustained frame rate when
    /// the CPU calc path can't hit the per-frame budget at full iteration
    /// count (e.g. cardioid neighbourhoods, deep Julia stalks on modest HW).
    /// User picks in Video Settings dialog; default Global preserves the
    /// prior auto-adaptive behaviour.</summary>
    public enum VideoIterCapMode
    {
        /// <summary>No cap. Calculator runs at full maxIterations for every
        /// frame. Best image quality, can drop frames on heavy regions /
        /// modest hardware. Recommended for strong HW.</summary>
        Off = 0,
        /// <summary>Global per-frame adaptive multiplier (existing
        /// behaviour). Frame elapsed &gt; 1.5× budget ratchets the cap down;
        /// frame elapsed &lt; 0.9× budget ratchets back up. Single multiplier
        /// applied to the whole frame.</summary>
        Global = 1,
        /// <summary>Per-tile adaptive cap (subdivides frame into a tile grid
        /// and caps each tile independently from prior-frame tile elapsed).
        /// Phase 1: routes to Global at runtime with a one-time console
        /// warning — real per-tile pass lands in Phase 2.</summary>
        PerTile = 2,
    }

    /// <summary>Direction model for the Adaptive slider sweep during a leg.
    /// Mirrors the FloatingMenu sweep mode so a config can replay it.</summary>
    public enum AdaptiveSweepMode
    {
        Forward = 0,
        Reverse = 1,
        PingPong = 2,
    }

    /// <summary>Shared Adaptive-sweep curve (#935). One definition for the
    /// Control Center HE Sweep, the slideshow per-leg sweep and the video
    /// slideshow sweep so all three map phase → value identically.</summary>
    public static class AdaptiveSweepMath
    {
        /// <summary>Adaptive value at <paramref name="phase"/> ∈ [0,1] of a
        /// sweep between <paramref name="start"/> and <paramref name="end"/>.
        /// Forward = start → end, Reverse = end → start, PingPong = start →
        /// end → start (duration split in half). Phase is clamped.</summary>
        public static int Value(double phase, int start, int end, AdaptiveSweepMode mode)
        {
            switch (mode)
            {
                case AdaptiveSweepMode.Reverse:
                    return Lerp(end, start, phase);
                case AdaptiveSweepMode.PingPong:
                    double pp = phase < 0.5 ? phase * 2.0 : (1.0 - phase) * 2.0;
                    return Lerp(start, end, pp);
                case AdaptiveSweepMode.Forward:
                default:
                    return Lerp(start, end, phase);
            }
        }

        /// <summary>Value the sweep sits at when a cycle begins.</summary>
        public static int Initial(int start, int end, AdaptiveSweepMode mode) => Value(0.0, start, end, mode);

        /// <summary>Value the sweep parks at when a non-looping cycle ends.</summary>
        public static int Terminal(int start, int end, AdaptiveSweepMode mode) => Value(1.0, start, end, mode);

        private static int Lerp(int a, int b, double t)
        {
            t = Math.Clamp(t, 0.0, 1.0);
            return (int)Math.Round(a + (b - a) * t);
        }
    }

    /// <summary>Adaptive-sweep block: drives the Adaptive slider over a leg
    /// from <see cref="Start"/> to <see cref="End"/> using <see cref="Mode"/>.
    /// Disabled when <see cref="Enabled"/> is false.</summary>
    public sealed class AdaptiveSweepConfig
    {
        public bool Enabled { get; set; }
        public int Start { get; set; } = 0;
        public int End { get; set; } = 100;
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public AdaptiveSweepMode Mode { get; set; } = AdaptiveSweepMode.Forward;
        public bool Loop { get; set; }

        /// <summary>When the parent <see cref="SlideshowConfig.AudioReactive"/>
        /// is on and the slideshow has a live BeatSource, the sweep cycle
        /// duration becomes <c>BeatFraction × beatPeriodMs</c>. Mirrors the
        /// <c>FadeBeatFraction</c> knob in AudioSettings: 1.0 = one beat per
        /// full sweep, 0.5 = half-beat, 4.0 = four-beat cycle. Clamped to
        /// [0.0625, 32] at consumer-time. Ignored when audio-reactive is off
        /// (the wall-clock <c>legMs</c> envelope is used instead).</summary>
        public double BeatFraction { get; set; } = 1.0;
    }

    /// <summary>Post-FX block snapshot. Concrete fields kept loose for now
    /// (Phase 2 will populate the full set once the dialog binds them);
    /// captured as a name + intensity grab-bag so the schema can evolve
    /// without rewriting the file on every UI tweak.</summary>
    public sealed class PostFxConfig
    {
        public bool Enabled { get; set; }
        public Dictionary<string, double> Values { get; set; } = new();
    }

    /// <summary>Video motion settings carried inside a Video-type config,
    /// edited in the Slideshow form's Video motion block (#2081; was the Video
    /// Settings dialog). The --batch slideshow path reads SecondsPerLeg,
    /// ThemesPerLeg and Reverse. The recording / quality fields below are
    /// legacy: since #2081 they come from the shared <see cref="OutputProfile"/>
    /// and are kept only so older files load unchanged.</summary>
    public sealed class VideoSettingsConfig
    {
        /// <summary>Speed preset name: Slow | Medium | Fast | Custom
        /// (<see cref="VideoLegSpeed"/>: 15 / 8 / 4 s since #2082, the same as Video Zoom).</summary>
        public string SpeedPreset { get; set; } = "Medium";

        /// <summary>Custom seconds value used only when
        /// <see cref="SpeedPreset"/>=Custom (else derived from the preset).</summary>
        public double CustomSeconds { get; set; } = 8.0;

        /// <summary>Effective per-leg duration in seconds. Resolved from
        /// preset/custom at OK time so consumers don't repeat the lookup.
        /// #2082: default 8 s (Medium), which --batch already used for a preset
        /// without a Video block; it was 30 s live.</summary>
        public double SecondsPerLeg { get; set; } = 8.0;

        /// <summary>Inter-leg pause in milliseconds (slideshow only).</summary>
        public int PauseBetweenMs { get; set; } = 7_000;

        /// <summary>Hold log-zoom rate constant across regions and scale
        /// per-leg duration with region depth.</summary>
        public bool ConstantRate { get; set; }

        /// <summary>Reverse zoom: start at the target and zoom out to classic.</summary>
        public bool Reverse { get; set; }

        /// <summary>Legacy (#2081: Output profile). Record an MP4 alongside playback.</summary>
        public bool SaveVideo { get; set; }

        /// <summary>Legacy (#2081: Output profile). Record a lossless PNG sequence.</summary>
        public bool SaveLossless { get; set; }

        /// <summary>Legacy (#2081: Output profile). Post-capture re-encode choice for the PNG sequence:
        /// None | LosslessH264Mp4 | Ffv1Mkv | HighQualityH264Mp4.</summary>
        public string LosslessEncode { get; set; } = "None";

        /// <summary>Legacy (#2081: Output profile). Temporal smoothing strength 0..100.</summary>
        public int TaaSmoothing { get; set; } = 55;

        /// <summary>Legacy (#2081: Output profile). Band-edge dither enable.</summary>
        public bool BandDither { get; set; }

        /// <summary>Legacy (#2081: Output profile). Band-dither strength 0..100.</summary>
        public int BandDitherStrength { get; set; } = 25;

        /// <summary>Enable in-leg color-theme fade (Phase 3 feature).</summary>
        public bool ThemeFadeEnabled { get; set; } = true;

        /// <summary>Number of themes shown per leg (drives the fade schedule).</summary>
        public int ThemesPerLeg { get; set; } = 3;

        /// <summary>Legacy (#2081: Output profile). Adaptive iteration-cap policy
        /// applied per frame during playback / record.</summary>
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public VideoIterCapMode IterCapMode { get; set; } = VideoIterCapMode.Global;

        /// <summary>Loose bag for forward-compat fields not yet promoted.</summary>
        public Dictionary<string, string> Extras { get; set; } = new();
    }

    /// <summary>One slideshow preset. Identified by <see cref="Name"/>;
    /// stored keyed in <see cref="SlideshowConfigLibrary"/>.</summary>
    public sealed class SlideshowConfig
    {
        /// <summary>User-visible preset name. Doubles as the library key.</summary>
        public string Name { get; set; } = "Default";

        [JsonConverter(typeof(JsonStringEnumConverter))]
        public SlideshowType Type { get; set; } = SlideshowType.Image;

        /// <summary>Timing + fade DTO (legacy SlideshowSettings shape).
        /// Always present so audio-OFF playback has values to drive timing.</summary>
        public SlideshowSettings Timing { get; set; } = new();

        /// <summary>Master audio-reactive toggle for this preset.
        /// AudioSettings (sensitivity, BPM, EQ, etc) live in their own file.</summary>
        public bool AudioReactive { get; set; }

        /// <summary>Whitelist of region names. How it is read depends on
        /// <see cref="RegionPick"/>: for <see cref="SlideshowRegionPick.AllMatching"/>
        /// empty = all eligible; for a hand-pick or favourites empty = none.</summary>
        public List<string> IncludedRegions { get; set; } = new();

        /// <summary>#2082 — where the regions come from (all matching, a hand-pick,
        /// or the Library favourites). Default AllMatching keeps older presets as they were.</summary>
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public SlideshowRegionPick RegionPick { get; set; } = SlideshowRegionPick.AllMatching;

        /// <summary>Whitelist of color theme names. Null/empty = all eligible.</summary>
        public List<string> IncludedColorThemes { get; set; } = new();

        /// <summary>#2082 — which themes play. <see cref="SlideshowThemePick.RegionOwn"/>
        /// is the only choice the engines read directly; the others are kept in
        /// <see cref="IncludedColorThemes"/> and <c>Timing.RandomizeThemes</c> as before.</summary>
        [JsonConverter(typeof(JsonStringEnumConverter))]
        public SlideshowThemePick ThemePick { get; set; } = SlideshowThemePick.Any;

        /// <summary>Restrict regions by fractal type. Empty = no fractal-type filter.
        /// Stored as enum names so the JSON stays readable and survives enum reordering.</summary>
        public List<string> FilterFractalTypes { get; set; } = new();

        /// <summary>Restrict regions by quality-preset name. Empty = no quality filter.</summary>
        public List<string> FilterQualityPresets { get; set; } = new();

        /// <summary>Whitelist of animation names. Null/empty = every library
        /// animation is eligible. Peer of <see cref="IncludedColorThemes"/>;
        /// consulted only when <see cref="Type"/>=Animation (Animation Roadmap
        /// Phase 4).</summary>
        public List<string> IncludedAnimations { get; set; } = new();

        /// <summary>Restrict animations by tag. Empty = no tag filter. An
        /// animation survives when it carries at least one tag in this list.
        /// Peer of <see cref="FilterFractalTypes"/> (Animation Roadmap
        /// Phase 4).</summary>
        public List<string> FilterAnimations { get; set; } = new();

        /// <summary>When true, the Animation slideshow ignores any animation
        /// the picked region carries and instead draws a random library
        /// animation whose <c>TargetFractalTypes</c> include the region's
        /// fractal type. When false, a region's attached animation wins if it
        /// has one (Animation Roadmap Phase 4).</summary>
        public bool RandomizeAnimationsByFractalType { get; set; }

        /// <summary>Opt-in animation support for the Image and Video slideshow
        /// types. When true, each leg resolves an animation the same way the
        /// Animation type does (region-attached or a random type-compatible
        /// library animation) and plays it during the leg. When false — the
        /// default — Image / Video behave exactly as before (no animation).
        /// Ignored for <see cref="Type"/>=Animation, which always animates
        /// (Animation Roadmap Phase 5).</summary>
        public bool EnableAnimations { get; set; }

        /// <summary>When animations are enabled, give a zoomable-2D video leg
        /// whose family carries a natural complex constant (Julia c, Phoenix p,
        /// Glynn c) that no authored animation drives a gentle default
        /// constant-path drift instead of a plain point-zoom (#92 / P2).
        /// Default on. No effect when <see cref="EnableAnimations"/> is off, on
        /// families without such a constant, or when the constant is already
        /// animated.</summary>
        public bool AutoConstantDrift { get; set; } = true;

        /// <summary>Per-leg variance of the default constant drift (#801): begin
        /// each leg at a small bounded random offset from the authored constant.
        /// Requires <see cref="AutoConstantDrift"/>. Default off.</summary>
        public bool VaryConstantStart { get; set; }

        /// <summary>Per-leg variance of the default constant-drift speed (#801):
        /// randomise how fast the constant travels each leg, within a tasteful
        /// band. Requires <see cref="AutoConstantDrift"/>. Default off.</summary>
        public bool VaryConstantSpeed { get; set; }

        /// <summary>Ken-Burns motion on non-spatial static-hold legs (#806): pan +
        /// gently zoom the held frame in image space instead of sitting still.
        /// Default off.</summary>
        public bool KenBurnsOnHold { get; set; }

        /// <summary>Mid-leg param sweep on sweepable non-spatial hold families
        /// (#806): Logistic r-window pan, AcidWarp flow morph. Default off.</summary>
        public bool SweepParamsOnHold { get; set; }

        /// <summary>#954 — per-leg motion override for the video slideshow. Auto =
        /// the per-family routing above (zoom / camera dolly / hold with the
        /// Ken-Burns + sweep toggles); an explicit mode is adapted per family by
        /// VideoMotionPlan.Resolve.</summary>
        public VideoMotionMode VideoMotion { get; set; } = VideoMotionMode.Auto;

        /// <summary>#954 — swing a 3D camera leg's azimuth this many degrees over
        /// the leg (0 = no orbit).</summary>
        public double VideoOrbitDegrees { get; set; }

        /// <summary>Adaptive-sweep block. Drives the Adaptive slider per leg.</summary>
        public AdaptiveSweepConfig AdaptiveSweep { get; set; } = new();

        /// <summary>Post-FX block snapshot.</summary>
        public PostFxConfig PostFx { get; set; } = new();

        /// <summary>Video Zoom settings, used only when <see cref="Type"/>=Video.
        /// Null otherwise so the JSON stays tidy.</summary>
        public VideoSettingsConfig? Video { get; set; }

        // Clone via a JSON round-trip rather than member-wise copy. A
        // hand-rolled clone silently dropped any newly-added field (RandomSeed
        // did exactly that until this was fixed), because the copy list has to
        // be kept in lockstep with the properties by hand. Serializing to the
        // same JSON shape the config persists in guarantees every persisted
        // property is carried, so new fields can't vanish on save/cancel.
        private static readonly JsonSerializerOptions CloneOpts = new();

        /// <summary>Deep clone — used by the VM working copy and by save/cancel
        /// round-trips so an in-flight edit never mutates the on-disk config.</summary>
        public SlideshowConfig Clone()
        {
            var clone = JsonSerializer.Deserialize<SlideshowConfig>(
                            JsonSerializer.Serialize(this, CloneOpts), CloneOpts)
                        ?? new SlideshowConfig();

            // Normalise nullable collections / sub-blocks to non-null (parity
            // with the old member-wise clone) so consumers enumerate without
            // null guards. Data is already copied above; this is null-safety
            // only, not a per-field maintenance list.
            clone.Timing ??= new();
            clone.IncludedRegions ??= new();
            clone.IncludedColorThemes ??= new();
            clone.FilterFractalTypes ??= new();
            clone.FilterQualityPresets ??= new();
            clone.IncludedAnimations ??= new();
            clone.FilterAnimations ??= new();
            clone.AdaptiveSweep ??= new();
            clone.PostFx ??= new();
            return clone;
        }

        /// <summary>Factory: build a default config from the legacy
        /// SlideshowSettings shape (used during migration).</summary>
        public static SlideshowConfig FromLegacy(string name, SlideshowSettings legacy, bool audioReactive)
        {
            return new SlideshowConfig
            {
                Name = name,
                Type = SlideshowType.Image,
                Timing = legacy ?? new SlideshowSettings(),
                AudioReactive = audioReactive,
            };
        }
    }
}
